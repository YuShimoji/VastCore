using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>掘れる地形の試作（VGS-025）を開くメニューと、固定の視点での掘る前・掘った後の撮影。</summary>
    public static class RegionDigMenu
    {
        /// <summary>
        /// コマンドライン用。同じ視点で before-*.png（掘る前）と after-*.png（掘った後）を -regionOut へ書き、終了する。
        /// 指定: -digVoxel 0.25（升目 m）。画面を使うので -nographics は付けない。
        /// </summary>
        public static void CaptureFromCommandLine()
        {
            int exit = 1;
            try
            {
                string output = Path.GetFullPath(RegionMapMenu.Argument("-regionOut", "artifacts/region-map/dig"));
                Directory.CreateDirectory(output);
                RegionTerrainViewMenu.UseBuildQuality();
                ShaderUtil.allowAsyncCompilation = false;
                RegionDigPrototype prototype = Create();
                prototype.Build();
                // 1 枚目は、影と草の用意のために捨てる
                RegionTerrainViewMenu.Capture(prototype.Eye, null, null);
                foreach (string state in new[] { "before", "after" })
                {
                    if (state == "after") prototype.DigSample();
                    foreach (RegionDigSample.View view in prototype.Sample.Views)
                    {
                        if (state == "before" && (view.Name == "inside" || view.Name == "face")) continue;
                        prototype.Look(view);
                        // 面が裏向きだと、絵も当たり判定も抜ける
                        if (!Physics.Raycast(prototype.Eye.transform.position, Vector3.down, 12f))
                            throw new InvalidOperationException("No ground below the eye of view " + view.Name);
                        RegionTerrainViewMenu.Capture(prototype.Eye, null, null);
                        RegionTerrainViewMenu.Capture(prototype.Eye, output, state + "-" + view.Name + ".png");
                        prototype.ShowGrass(false);
                        RegionTerrainViewMenu.Capture(prototype.Eye, output, state + "-" + view.Name + "-no-grass.png");
                        prototype.ShowGrass(true);
                    }
                }
                prototype.Backlit(true);
                foreach (RegionDigSample.View view in prototype.Sample.Views)
                {
                    if (view.Name != "mouth" && view.Name != "pit") continue;
                    prototype.Look(view);
                    RegionTerrainViewMenu.Capture(prototype.Eye, null, null);
                    RegionTerrainViewMenu.Capture(prototype.Eye, output, "after-" + view.Name + "-backlit.png");
                }
                Report(prototype, output);
                exit = 0;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
            EditorApplication.Exit(exit);
        }

        internal static RegionDigPrototype Create()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var prototype = new GameObject("Dig prototype").AddComponent<RegionDigPrototype>();
            if (float.TryParse(RegionMapMenu.Argument("-digVoxel", ""), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float voxel))
                prototype.voxelMeters = voxel;
            return prototype;
        }

        internal static void Report(RegionDigPrototype prototype, string output)
        {
            var text = new StringBuilder();
            RegionDigVolume volume = prototype.Site.Volume;
            text.AppendLine($"voxel {volume.Spec.VoxelMeters} m, size {volume.Spec.SizeMeters} m, bricks {volume.BrickCount}, density {volume.DensityBytes / 1048576f:F1} MB");
            text.AppendLine("edits,bricks,triangles,worker_ms,upload_ms,collider_ms,seen_ms,solid_ms");
            foreach (RegionDigSite.Timing t in prototype.Site.Timings)
                text.AppendLine(FormattableString.Invariant(
                    $"{t.Edits},{t.Bricks},{t.Triangles},{t.WorkerMs:F2},{t.UploadMs:F2},{t.ColliderMs:F2},{t.SeenMs:F2},{t.SolidMs:F2}"));
            File.WriteAllText(Path.Combine(output, "dig-timing.csv"), text.ToString());
            Debug.Log("[RegionMap] 掘る試作 " + text);
        }
    }
}
