using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Vastcore.RegionMap.Characters;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>
    /// 窓を出さずにキャラクターを撮る（-batchmode、-nographics は付けない）。
    /// 起動例: Unity.exe -batchmode -projectPath . -executeMethod Vastcore.RegionMap.Editor.CharacterReview.RunFromCommandLine -characterOut D:/out
    /// -characterWatch true では終了せず、-characterOut の request.txt（キャラクターの id をコンマ区切り、refresh でコードの読み直し、stop で終了）を待って撮り直す。
    /// </summary>
    public static class CharacterReview
    {
        private const string ResourcesFolder = "Assets/Resources";
        private const string WatchKey = "Vastcore.CharacterReview.Watch";
        private static string _output;

        [InitializeOnLoadMethod]
        private static void Resume()
        {
            string output = SessionState.GetString(WatchKey, "");
            if (output.Length == 0) return;
            _output = output;
            ShaderUtil.allowAsyncCompilation = false;
            EditorApplication.update += Watch;
        }

        public static void RunFromCommandLine()
        {
            _output = Path.GetFullPath(RegionMapMenu.Argument("-characterOut", "artifacts/characters"));
            Directory.CreateDirectory(_output);
            ShaderUtil.allowAsyncCompilation = false;
            if (RegionMapMenu.Argument("-characterWatch", "false") == "true")
            {
                SessionState.SetString(WatchKey, _output);
                EditorApplication.update += Watch;
                return;
            }
            bool ok = Shoot(RegionMapMenu.Argument("-character", "surveyor,windreader,courier"));
            EditorApplication.Exit(ok ? 0 : 1);
        }

        private static void Watch()
        {
            string request = Path.Combine(_output, "request.txt");
            if (!File.Exists(request)) { System.Threading.Thread.Sleep(100); return; }
            string text;
            try { text = File.ReadAllText(request).Trim(); File.Delete(request); }
            catch (IOException) { return; }
            if (text == "stop") { EditorApplication.update -= Watch; EditorApplication.Exit(0); return; }
            if (text == "refresh") { AssetDatabase.Refresh(); return; }
            Shoot(text);
        }

        private static bool Shoot(string ids)
        {
            string result = "";
            bool ok = true;
            try
            {
                var library = CharacterLibrary.FromFolder(ResourcesFolder);
                foreach (string id in ids.Split(','))
                {
                    if (!library.Recipes.TryGetValue(id.Trim(), out var recipe)) throw new ArgumentException("キャラクター " + id + " が無い");
                    using (var preview = new CharacterStudioPreview())
                    {
                        double at = EditorApplication.timeSinceStartup;
                        preview.Show(library, recipe);
                        result += string.Format("{0}: 三角形 {1}、骨 {2}、揺れる関節 {3}、組み立て {4:0} ms\n", recipe.id, preview.Rig.TriangleCount,
                            preview.Rig.Renderer.bones.Length, preview.Rig.SwayBoneCount, (EditorApplication.timeSinceStartup - at) * 1000.0);
                        Sheet(preview, recipe.id);
                        Motion(preview, recipe.id);
                    }
                }
                result += "PASS\n";
            }
            catch (Exception ex) { ok = false; result += "FAIL: " + ex + "\n"; }
            File.WriteAllText(Path.Combine(_output, "result.txt"), result);
            Debug.Log("[Character] " + result);
            return ok;
        }

        private static void Run(CharacterStudioPreview preview, float seconds, float speed, bool grounded = true, bool crouch = false)
        {
            for (float t = 0f; t < seconds; t += 1f / 60f) preview.Advance(1f / 60f, speed, grounded, crouch);
        }

        private static void Sheet(CharacterStudioPreview preview, string id)
        {
            Run(preview, 1.5f, 0f);
            Save(id + "-sheet.png",
                preview.Shoot(560, 1000, 0f, 2f, 3.75f, 0.80f), preview.Shoot(560, 1000, 90f, 2f, 3.75f, 0.80f), preview.Shoot(560, 1000, 180f, 2f, 3.75f, 0.80f));
            Save(id + "-face.png", preview.Shoot(700, 700, 0f, 2f, 1.0f, 1.42f), preview.Shoot(700, 700, -38f, 4f, 1.0f, 1.42f), preview.Shoot(700, 700, 90f, 2f, 1.0f, 1.42f));
        }

        private static void Motion(CharacterStudioPreview preview, string id)
        {
            var shots = new Texture2D[8];
            Run(preview, 2f, 1.35f);
            for (int i = 0; i < 4; i++) { shots[i] = preview.Shoot(420, 620, i % 2 == 0 ? 62f : 140f, 6f, 4.3f, 0.80f); Run(preview, 0.17f, 1.35f); }
            Run(preview, 2f, 7.5f);
            for (int i = 4; i < 8; i++) { shots[i] = preview.Shoot(420, 620, i % 2 == 0 ? 62f : 140f, 6f, 4.3f, 0.80f); Run(preview, 0.12f, 7.5f); }
            Save(id + "-motion.png", shots);
        }

        private static void Save(string name, params Texture2D[] shots)
        {
            int width = 0, height = 0;
            foreach (var shot in shots) { width += shot.width; height = Mathf.Max(height, shot.height); }
            var sheet = new Texture2D(width, height, TextureFormat.RGB24, false);
            int x = 0;
            foreach (var shot in shots)
            {
                sheet.SetPixels(x, 0, shot.width, shot.height, shot.GetPixels());
                x += shot.width;
                Object.DestroyImmediate(shot);
            }
            File.WriteAllBytes(Path.Combine(_output, name), sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);
        }
    }
}
