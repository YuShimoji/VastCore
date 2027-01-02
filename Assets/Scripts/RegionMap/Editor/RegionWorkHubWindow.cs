using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Vastcore.RegionMap.Editor
{
    internal sealed class RegionWorkHubWindow : EditorWindow
    {
        private const string LedgerPath = "docs/02_design/environment-readiness.json";
        private const string RoutesPath = "Assets/Scripts/RegionMap/Editor/RegionWorkHubRoutes.json";
        private const string CoastScene = "Assets/Environments/CoastalWater/CoastalWater.unity";
        private const string RunsPath = "D:/AI-Runs/VastCore";
        private const string HybridPlayer = "grassland-vegetation-integration/blade-geometry-pilot/hybrid-capture/player";
        private const string All = "すべて";
        private const string Waiting = "本人確認待ち";
        private const string Latest = "各対象の最新";

        [Serializable] private sealed class Ledger { public Hub workHub; }
        [Serializable] private sealed class Hub { public Track[] tracks; }
        [Serializable] private sealed class Track { public string title; public Target[] targets; }
        [Serializable] private sealed class Target { public string id, title; public Milestone[] history; }
        [Serializable] private sealed class Milestone
        {
            public string date, version, kind, headline, summary, status, decision;
            public Evidence[] links, media;
        }
        [Serializable] private sealed class Evidence { public string label, run, repo, url; }
        [Serializable] private sealed class Routes { public ReviewRoute[] entries; }
        [Serializable] private sealed class ReviewRoute
        {
            public string target, version, note;
            public Destination[] destinations;
        }
        [Serializable] private sealed class Destination
        {
            public string label, kind, package, variant;
            public int seed;
            public bool modern;
            public float x, y;
        }

        [SerializeField] private string date = All, track = All, section = All, state = Waiting;
        private Label count;
        private HelpBox message;
        private ScrollView results;
        private readonly List<(Track track, Target target, Milestone item, bool latest)> rows = new();
        private ReviewRoute[] routes = Array.Empty<ReviewRoute>();
        private string projectRoot;

        [MenuItem("Vastcore/Debug/Work Hub")]
        private static void OpenWindow()
        {
            var window = GetWindow<RegionWorkHubWindow>("Work Hub");
            window.minSize = new Vector2(540, 320);
        }

        public void CreateGUI()
        {
            projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            rootVisualElement.Clear();
            rootVisualElement.style.paddingLeft = 12;
            rootVisualElement.style.paddingRight = 12;
            var header = new Toolbar();
            header.Add(new ToolbarButton(() => OpenEvidence(new Evidence { run = "work-hub/index.html" })) { text = "Work Hub を開く" });
            header.Add(new ToolbarButton(RegionTerrainEditorWindow.OpenWindow) { text = "地形・地質エディター" });
            header.Add(new ToolbarButton(CreateGUI) { text = "台帳を再読込" });
            rootVisualElement.Add(header);
            message = new HelpBox("", HelpBoxMessageType.Info);
            message.style.display = DisplayStyle.None;
            rootVisualElement.Add(message);

            try
            {
                var ledger = JsonUtility.FromJson<Ledger>(File.ReadAllText(Path.Combine(projectRoot, LedgerPath)));
                var routeAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(RoutesPath);
                if (ledger?.workHub?.tracks == null || !routeAsset)
                    throw new InvalidDataException("Work Hub の台帳または確認地点が見つかりません。");
                routes = JsonUtility.FromJson<Routes>(routeAsset.text)?.entries ?? Array.Empty<ReviewRoute>();
                rows.Clear();
                foreach (Track lane in ledger.workHub.tracks)
                foreach (Target target in lane.targets)
                for (int index = 0; index < target.history.Length; index++)
                    rows.Add((lane, target, target.history[index], index == target.history.Length - 1));
            }
            catch (Exception error) when (error is IOException || error is ArgumentException || error is UnauthorizedAccessException)
            {
                ShowMessage(error.Message, HelpBoxMessageType.Error);
                return;
            }

            var filters = new VisualElement();
            filters.style.flexDirection = FlexDirection.Row;
            filters.style.flexWrap = Wrap.Wrap;
            filters.style.marginTop = 8;
            AddFilter(filters, "日付", Options(rows.Select(row => row.item.date).OrderByDescending(value => value, StringComparer.Ordinal)), date, value => date = value);
            AddFilter(filters, "作業系統", Options(rows.Select(row => row.track.title)), track, value => track = value);
            AddFilter(filters, "作業区切り", Options(rows.Select(row => row.item.kind).OrderBy(value => value)), section, value => section = value);
            AddFilter(filters, "表示", new List<string> { Waiting, Latest, All }, state, value => state = value);
            rootVisualElement.Add(filters);
            count = new Label();
            count.style.marginTop = 7;
            count.style.marginBottom = 4;
            rootVisualElement.Add(count);
            results = new ScrollView();
            results.style.flexGrow = 1;
            results.style.minHeight = 0;
            rootVisualElement.Add(results);
            RefreshRows();
        }

        private static List<string> Options(IEnumerable<string> values) =>
            new[] { All }.Concat(values.Where(value => !string.IsNullOrEmpty(value)).Distinct()).ToList();

        private void AddFilter(VisualElement filters, string label, List<string> options, string current, Action<string> select)
        {
            if (!options.Contains(current)) select(current = options[0]);
            var field = new PopupField<string>(options, options.IndexOf(current));
            field.style.minWidth = 150;
            field.style.maxWidth = 238;
            field.RegisterValueChangedCallback(change => { select(change.newValue); RefreshRows(); });
            var group = new VisualElement();
            group.Add(new Label(label));
            group.Add(field);
            filters.Add(group);
        }

        private void RefreshRows()
        {
            results.Clear();
            results.scrollOffset = Vector2.zero;
            var matches = rows.Where(row => (date == All || row.item.date == date)
                && (track == All || row.track.title == track) && (section == All || row.item.kind == section)
                && (state == All || row.latest && (state == Latest || row.item.status == "waiting-user")))
                .OrderByDescending(row => row.item.date, StringComparer.Ordinal).ThenByDescending(row => row.latest).ToList();
            count.text = $"{matches.Count} 件";
            if (matches.Count == 0) results.Add(new Label("条件に一致する項目がありません。「表示」を「すべて」にすると過去の区切りも検索できます。"));
            foreach (var row in matches)
                AddRow(row.track, row.target, row.item, row.latest);
        }

        private void AddRow(Track lane, Target target, Milestone item, bool latest)
        {
            var card = new Box();
            card.style.marginBottom = 6;
            card.style.paddingLeft = card.style.paddingRight = 8;
            card.style.paddingTop = card.style.paddingBottom = 5;
            var title = Write(card, $"{item.date}　 {target.title}" + (latest && item.status == "waiting-user" ? "　［本人確認待ち］" : ""));
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            Write(card, $"{lane.title}  /  {item.kind}  /  {item.version}");
            Write(card, item.decision ?? item.headline ?? item.summary);
            var route = routes.FirstOrDefault(entry => entry.target == target.id && entry.version == item.version);
            if (!string.IsNullOrEmpty(route?.note)) Write(card, route.note);
            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.flexWrap = Wrap.Wrap;
            card.Add(actions);
            if (route?.destinations?.Length > 0)
            {
                Destination selected = route.destinations[0];
                if (route.destinations.Length > 1)
                {
                    var places = new PopupField<Destination>(route.destinations.ToList(), 0, place => place.label, place => place.label);
                    places.RegisterValueChangedCallback(change => selected = change.newValue);
                    actions.Add(places);
                }
                var launch = new Button(() => Launch(selected)) { text = "実機を開く" };
                launch.tooltip = "登録された確認地点を開きます。";
                actions.Add(launch);
            }
            else if (string.IsNullOrEmpty(route?.note)) Write(card, "この区切りの Unity 確認地点は未登録です。");

            var evidence = (item.links ?? Array.Empty<Evidence>()).Concat(item.media ?? Array.Empty<Evidence>()).ToList();
            if (evidence.Count > 0)
            {
                var comparison = new ToolbarMenu { text = "比較・資料" };
                foreach (Evidence link in evidence)
                    comparison.menu.AppendAction(link.label, _ => OpenEvidence(link));
                actions.Add(comparison);
            }
            results.Add(card);
        }

        private static Label Write(VisualElement parent, string value)
        {
            var text = new Label(value);
            text.style.whiteSpace = WhiteSpace.Normal;
            parent.Add(text);
            return text;
        }

        private void Launch(Destination place)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ShowMessage("別の確認地点を開くには Play を停止してください。", HelpBoxMessageType.Info);
                return;
            }

            try
            {
                if (place.kind == "hybrid-player")
                {
                    OpenHybridPlayer(place.variant);
                    ShowMessage($"別ウィンドウで「{place.label}」を開きます。", HelpBoxMessageType.Info);
                    return;
                }
                bool opened;
                switch (place.kind)
                {
                    case "package": opened = RegionEnvironmentPackageMenu.OpenWorkHubPreview(place.package, false); break;
                    case "river": opened = RegionEnvironmentPackageMenu.OpenWorkHubPreview("AlpineRiverReach", true); break;
                    case "rain":
                    case "residential-water":
                        Scene previous = SceneManager.GetActiveScene();
                        if (place.kind == "rain") RegionEnvironmentPackageMenu.OpenResidentialRainPilot();
                        else RegionEnvironmentPackageMenu.OpenResidentialHydrologyPilot();
                        opened = previous != SceneManager.GetActiveScene();
                        break;
                    case "coast": opened = OpenScene(CoastScene); break;
                    case "dive":
                        opened = OpenScene(RegionMapMenu.ExplorerScenePath);
                        if (opened) RegionExplorer.QueueWorkHubDive(place.label, place.seed, place.modern, place.x, place.y);
                        break;
                    default: throw new InvalidDataException($"未対応の確認地点です ({place.kind})。");
                }
                if (!opened) return;
                ShowMessage($"Game で「{place.label}」を開きます。", HelpBoxMessageType.Info);
                EditorApplication.EnterPlaymode();
                EditorApplication.ExecuteMenuItem("Window/General/Game");
            }
            catch (Exception error)
            {
                ShowMessage($"「{place.label}」を開けませんでした。{error.Message}", HelpBoxMessageType.Error);
            }
        }

        private static void OpenHybridPlayer(string variant)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor)
                throw new InvalidOperationException("比較用 Player は Windows 用です。");
            if (variant != "B" && variant != "V6") throw new InvalidDataException("比較版の指定が正しくありません。");

            string directory = Path.GetFullPath(Path.Combine(RunsPath, HybridPlayer));
            string executable = Path.Combine(directory, "Res013Evidence.exe");
            string assembly = Path.Combine(directory, "Res013Evidence_Data/Managed/Vastcore.RegionMap.dll");
            if (!HasHash(executable, "A08DBCD28827579D1A88847819520A222197B70A4ADAE8D45623D7D452FFBD6B") ||
                !HasHash(assembly, "0C81894BE04FF30D89AEC15A3E7A3F12D40A0C6E6E0E3281C96A1184DBD09819"))
                throw new InvalidDataException("収録に使った比較用 Player が見つからないか、版が異なります。比較・資料から収録結果を開けます。");

            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = executable,
                Arguments = "-force-d3d11 -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -grassTrialVariant " + variant,
                WorkingDirectory = directory,
                UseShellExecute = false
            };
            using var process = System.Diagnostics.Process.Start(start);
            if (process == null) throw new InvalidOperationException("比較用 Player を起動できませんでした。");
        }

        private static bool HasHash(string path, string expected)
        {
            if (!File.Exists(path)) return false;
            using var input = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") == expected;
        }

        private static bool OpenScene(string path)
        {
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(path)) throw new FileNotFoundException(path);
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            return true;
        }

        private void OpenEvidence(Evidence link)
        {
            if (Uri.TryCreate(link.url, UriKind.Absolute, out Uri uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                Application.OpenURL(uri.AbsoluteUri);
                return;
            }
            string root = string.IsNullOrEmpty(link.run) ? projectRoot : RunsPath;
            string relative = string.IsNullOrEmpty(link.run) ? link.repo : link.run;
            if (!string.IsNullOrEmpty(relative))
            {
                string directory = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string path = Path.GetFullPath(Path.Combine(directory, relative));
                if (path.StartsWith(directory, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    Application.OpenURL(new Uri(path).AbsoluteUri);
                    return;
                }
            }
            ShowMessage($"この端末で資料を開けませんでした。{link.label}  {relative ?? link.url}", HelpBoxMessageType.Warning);
        }

        private void ShowMessage(string value, HelpBoxMessageType type)
        {
            message.text = value;
            message.messageType = type;
            message.style.display = DisplayStyle.Flex;
        }
    }
}
