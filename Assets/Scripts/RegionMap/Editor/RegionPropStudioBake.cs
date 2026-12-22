using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    internal static class RegionPropStudioBake
    {
        public static bool Busy { get; private set; }

        static string Blender()
        {
            var install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blender Foundation");
            var paths = new List<string> { Environment.GetEnvironmentVariable("BLENDER_PATH") };
            if (Directory.Exists(install))
                paths.AddRange(Directory.GetDirectories(install, "Blender *").OrderByDescending(s => s)
                    .Select(d => Path.Combine(d, "blender.exe")));
            paths.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(d => Path.Combine(d.Trim('"'), "blender.exe")));
            return paths.FirstOrDefault(File.Exists) ??
                throw new FileNotFoundException("Blender が見つかりません。BLENDER_PATH に blender.exe のフルパスを設定してください。");
        }

        static async Task Generate(string executable, string recipe, string output)
        {
            var info = new ProcessStartInfo(executable,
                "-b --factory-startup --python-exit-code 1 -P scripts/blender/build_recipe_tree.py -- " +
                $"--recipe \"{recipe}\" --out \"{output}\" --check")
            {
                WorkingDirectory = Directory.GetCurrentDirectory(), UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
            };
            using var process = Process.Start(info);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await Task.Run(() => process.WaitForExit());
            var log = (await stdout + "\n" + await stderr).Trim();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Blender 終了コード {process.ExitCode}\n" +
                    log.Substring(Math.Max(0, log.Length - 600)));
        }

        public static async Task Run(RegionPropStudioSession session)
        {
            if (Busy || !session.CanBake || session.Dirty)
                throw new InvalidOperationException("木・低木のレシピを保存し、カタログの変種数を確認してください。");
            session.CheckCatalog();
            var recipe = session.Shape;
            recipe.CheckCurrent();
            var prop = session.Selected.Prop;
            var executable = Blender();
            string folder = $"{prop.Domain}/{prop.Id}";
            string target = $"{RegionPropAssets.ModelsRoot}/{folder}";
            string stage = Path.GetFullPath("Library/PropStudio-" + Guid.NewGuid().ToString("N"));
            var names = prop.MeshVariants.SelectMany(v => Enumerable.Range(0, 3).Select(i => $"{v}_lod{i}.fbx"))
                .Append("model-source.json").ToArray();
            if (prop.Domain != "NAT" || Path.GetFileName(prop.Id) != prop.Id ||
                names.Any(n => Path.GetFileName(n) != n) || !Directory.Exists(target))
                throw new InvalidDataException("出力先が既存の植生モデルと一致しません。");
            Busy = true;
            try
            {
                var original = await Task.Run(() => names.ToDictionary(n => n, n => File.ReadAllBytes($"{target}/{n}")));
                Directory.CreateDirectory(stage);
                var input = Path.Combine(stage, Path.GetFileName(recipe.Path));
                File.Copy(recipe.Path, input);
                recipe.CheckCurrent();
                await Generate(executable, input, stage);
                session.CheckCatalog();
                recipe.CheckCurrent();
                string source = $"{stage}/{folder}";
                var sets = (JArray)JObject.Parse(File.ReadAllText($"{source}/model-source.json"))["sets"];
                if (sets.Count != prop.MeshVariants.Length || sets.Any(s => (string)s["recipe"] != session.Recipe.Id))
                    throw new InvalidDataException("生成記録がレシピと一致しません。");
                foreach (string n in names)
                {
                    if (new FileInfo($"{source}/{n}").Length == 0) throw new InvalidDataException("空の出力 " + n);
                    if (!File.ReadAllBytes($"{target}/{n}").SequenceEqual(original[n]))
                        throw new IOException("生成中にモデルが更新されました。" + n);
                }
                await Publish(names, source, target, original, session);
            }
            finally
            {
                Busy = false;
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
            }
        }

        static async Task Publish(string[] names, string source, string target,
            Dictionary<string, byte[]> original, RegionPropStudioSession session)
        {
            var prop = session.Selected.Prop;
            var written = new List<string>();
            var generated = names.ToDictionary(n => n, n => File.ReadAllBytes($"{source}/{n}"));
            bool StillOurs(string n) => File.Exists($"{target}/{n}") &&
                File.ReadAllBytes($"{target}/{n}").SequenceEqual(generated[n]);
            try
            {
                foreach (string n in names)
                {
                    if (!File.ReadAllBytes($"{target}/{n}").SequenceEqual(original[n]))
                        throw new IOException("差し替え前にモデルが更新されました。" + n);
                    File.Replace($"{source}/{n}", $"{target}/{n}", null);
                    written.Add(n);
                }
                await Import(written, target);
                session.CheckCatalog();
                session.Shape.CheckCurrent();
                if (!written.All(StillOurs)) throw new IOException("取込中にモデルが変更されました。外部の変更を残します。");
                var registry = RegionPropAssetDatabase.RebuildRuntimeRegistry();
                var entry = registry.Catalogs.Single(c => c.CatalogId == prop.Id);
                if (prop.MeshVariants.Any(id => !entry.Variants.Any(v =>
                    v.Variant == id && v.Lod0 && v.Lod1 && v.Lod2)))
                    throw new InvalidDataException("登録表に3段の LOD が揃っていません。");
            }
            catch
            {
                var restore = written.Where(StillOurs).ToList();
                foreach (var n in restore) File.WriteAllBytes($"{target}/{n}", original[n]);
                if (restore.Count > 0)
                {
                    await Import(restore, target);
                    RegionPropAssetDatabase.RebuildRuntimeRegistry();
                }
                throw;
            }
        }

        static async Task Import(List<string> files, string target)
        {
            foreach (var file in files)
            {
                // Unity asset operations require the editor thread. Yield between files.
                await Task.Yield();
                string path = $"{target}/{file}";
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                if (file.EndsWith(".fbx") && !AssetDatabase.LoadAssetAtPath<GameObject>(path))
                    throw new InvalidDataException("FBX 読込失敗 " + file);
            }
        }
    }
}
