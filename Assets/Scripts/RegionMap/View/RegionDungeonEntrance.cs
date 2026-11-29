using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// 通常ダイブ探索中の近景チャンクに配置される、進入可能な洞窟・ダンジョンの入口ポータル。
    /// </summary>
    internal sealed class RegionDungeonEntrance : MonoBehaviour
    {
        internal static readonly List<RegionDungeonEntrance> Active = new List<RegionDungeonEntrance>();
        internal const float EnterRadius = 4.8f;

        internal RegionDungeon Dungeon { get; private set; }
        internal Vector3 MouthPosition => transform.position + transform.forward * 1.6f + Vector3.up * 0.4f;
        internal Vector3 ExitStandPosition => transform.position + transform.forward * 6.8f + Vector3.up * 0.2f;
        internal float ExitYaw => transform.eulerAngles.y;

        private void OnEnable()
        {
            if (!Active.Contains(this)) Active.Add(this);
        }

        private void OnDisable()
        {
            Active.Remove(this);
        }

        internal static void AttachForChunk(RegionChunkView view, RegionData region, RegionWorldCoordinates coords)
        {
            if (view == null || view.Data == null || region == null || coords == null) return;
            if (view.Data.Id.Ring != RegionChunkRing.Near || region.Dungeons.Count == 0) return;

            for (int i = 0; i < region.Dungeons.Count; i++)
            {
                RegionDungeon dungeon = region.Dungeons[i];
                coords.MapToWorldMeters(dungeon.MapX, dungeon.MapY, out double eastM, out double southM);
                if (!view.Data.Contains(eastM, southM)) continue;

                float ground = view.Data.HeightAt(eastM, southM);
                float lx = (float)(eastM - view.Data.MinEastM);
                float lz = -(float)(southM - view.Data.MinSouthM);

                var go = new GameObject("Dungeon Entrance " + dungeon.Id);
                go.transform.SetParent(view.Root.transform, false);
                go.transform.localPosition = new Vector3(lx, ground, lz);
                go.transform.localRotation = Quaternion.Euler(0f, dungeon.EntranceYawDeg, 0f);

                var entrance = go.AddComponent<RegionDungeonEntrance>();
                entrance.Dungeon = dungeon;
                entrance.BuildPortalVisuals();
            }
        }

        private void BuildPortalVisuals()
        {
            Shader caveShader = Resources.Load<Shader>("RegionMap3D/CaveStone");
            Material rockMat = caveShader != null
                ? new Material(caveShader) { name = "Dungeon Mouth Rock", hideFlags = HideFlags.DontSave }
                : new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Dungeon Mouth Rock", hideFlags = HideFlags.DontSave };

            if (caveShader != null)
            {
                rockMat.SetFloat("_BedrockDetail", 1f);
                rockMat.SetFloat("_EntranceZ", -6f);
                rockMat.SetFloat("_WetnessStrength", 0.55f);
                Texture2D cliff = Resources.Load<Texture2D>("RegionMap3D/CaveMouth/CliffColor");
                Texture2D cliffNorm = Resources.Load<Texture2D>("RegionMap3D/CaveMouth/Cliff_Normal");
                Texture2D gravel = Resources.Load<Texture2D>("MapGenerator/Textures/Ground081_1K-JPG/Ground081_1K-JPG_Color");
                if (cliff != null) rockMat.SetTexture("_CliffPhoto", cliff);
                if (cliffNorm != null) rockMat.SetTexture("_CliffNormal", cliffNorm);
                if (gravel != null) rockMat.SetTexture("_CaveGravel", gravel);
            }

            Material darkMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"))
            {
                name = "Dungeon Void",
                hideFlags = HideFlags.DontSave,
                color = new Color(0.015f, 0.018f, 0.025f, 1f),
            };

            // 既存の風化岩アセットがあれば左右・庇の岩塊に使い、無ければ多角岩柱で門構えを組む
            GameObject boulderPrefab = Resources.Load<GameObject>("RegionMap3D/CaveMouth/WeatheredBoulder");
            Mesh outcropMesh = null;
            if (boulderPrefab != null)
            {
                MeshFilter[] filters = boulderPrefab.GetComponentsInChildren<MeshFilter>();
                for (int i = 0; i < filters.Length; i++)
                {
                    if (filters[i].name == "Outcrop" || outcropMesh == null)
                        outcropMesh = filters[i].sharedMesh;
                }
            }

            // 洞窟の奥行きを示す暗部トンネルバック
            GameObject darkBack = GameObject.CreatePrimitive(PrimitiveType.Cube);
            darkBack.name = "Cavern Abyss";
            darkBack.transform.SetParent(transform, false);
            darkBack.transform.localPosition = new Vector3(0f, 1.85f, -2.1f);
            darkBack.transform.localScale = new Vector3(3.4f, 3.8f, 2.2f);
            Destroy(darkBack.GetComponent<Collider>());
            darkBack.GetComponent<MeshRenderer>().sharedMaterial = darkMat;

            // 左右の岩壁支柱（コライダー付き）と上部の庇岩
            PlaceButtress("Left Buttress", new Vector3(-2.65f, 1.8f, -0.4f), new Vector3(2.3f, 4.4f, 3.6f), new Vector3(4f, 22f, -9f), outcropMesh, rockMat, true);
            PlaceButtress("Right Buttress", new Vector3(2.65f, 1.8f, -0.4f), new Vector3(2.3f, 4.4f, 3.6f), new Vector3(-5f, -31f, 11f), outcropMesh, rockMat, true);
            PlaceButtress("Lintel Overhang", new Vector3(0f, 4.15f, -0.8f), new Vector3(6.6f, 2.1f, 4.5f), new Vector3(10f, 14f, 4f), outcropMesh, rockMat, true);
            PlaceButtress("Rear Backing", new Vector3(0f, 2.1f, -3.5f), new Vector3(6.8f, 4.6f, 1.8f), Vector3.zero, outcropMesh, rockMat, true);

            // 入口を示す探索ランタン（暖色の道標）
            var lanternGo = new GameObject("Entrance Lantern");
            lanternGo.transform.SetParent(transform, false);
            lanternGo.transform.localPosition = new Vector3(-1.45f, 2.35f, 1.45f);
            Light light = lanternGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.0f, 0.72f, 0.36f);
            light.intensity = 3.2f;
            light.range = 16f;
            light.shadows = LightShadows.None;

            GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Cube);
            beacon.name = "Lantern Post";
            beacon.transform.SetParent(transform, false);
            beacon.transform.localPosition = new Vector3(-1.45f, 1.15f, 1.45f);
            beacon.transform.localScale = new Vector3(0.16f, 2.3f, 0.16f);
            beacon.GetComponent<MeshRenderer>().sharedMaterial = rockMat;
        }

        private void PlaceButtress(string partName, Vector3 localPos, Vector3 scale, Vector3 euler, Mesh mesh, Material mat, bool collider)
        {
            GameObject go;
            if (mesh != null)
            {
                go = new GameObject(partName);
                go.transform.SetParent(transform, false);
                Vector3 span = mesh.bounds.size;
                Vector3 fit = new Vector3(
                    scale.x / Mathf.Max(0.1f, span.x),
                    scale.y / Mathf.Max(0.1f, span.y),
                    scale.z / Mathf.Max(0.1f, span.z));
                go.transform.localPosition = localPos;
                go.transform.localRotation = Quaternion.Euler(euler);
                go.transform.localScale = fit;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                if (collider) go.AddComponent<BoxCollider>();
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = partName;
                go.transform.SetParent(transform, false);
                go.transform.localPosition = localPos;
                go.transform.localRotation = Quaternion.Euler(euler);
                go.transform.localScale = scale;
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                if (!collider) Destroy(go.GetComponent<Collider>());
            }
        }
    }
}
