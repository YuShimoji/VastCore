using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>セルごとの土地の種類。探索地点の配置規則と表示の説明に使う。</summary>
    public enum RegionBiome : byte
    {
        Ocean = 0,
        Coast = 1,
        Desert = 2,
        Savanna = 3,
        Grassland = 4,
        Forest = 5,
        Rainforest = 6,
        Taiga = 7,
        Tundra = 8,
        Snow = 9,
        Rock = 10,
        River = 11,
        Lake = 12,
    }

    /// <summary>
    /// 生成した地域の全データ。配列は北西の角から行ごとに並ぶ（添字 = x + y * Resolution、y は南向き）。
    /// 地図座標は X・Y とも 0〜100 で、X は東向き、Y は南向き。
    /// </summary>
    public sealed class RegionData
    {
#if QUALITY_PROBE
        internal float?[] SatelliteRock;
#endif
        public const float MapUnits = 100f;

        public readonly int Resolution;
        public readonly float SizeKm;
        public readonly RegionSpec Spec;

        /// <summary>標高（m）。海面は 0、海は負の値。</summary>
        public readonly float[] Height;

        /// <summary>上流から集まる水の量（降水で重み付けしたセル数）。</summary>
        public readonly float[] Flow;

        /// <summary>気温（℃）。</summary>
        public readonly float[] Temperature;

        /// <summary>湿り気（0〜1）。</summary>
        public readonly float[] Moisture;

        /// <summary>湖の深さ（m）。湖でなければ 0。</summary>
        public readonly float[] LakeDepth;

        // 侵食の前の窪地から残した湖がある（湖ごとの水面は 地面 + LakeDepth）。広域と拡大で同じ水面を使う。
        internal bool RetainedLakes;

        public readonly RegionBiome[] Biome;
        public RegionFieldGrid Fields; // Optional near-ring cultivation trial, never on the world map.

        /// <summary>侵食のしやすさ（BuildBase で計算）。硬い所が小さく、軟らかい所が大きい。地質3種の重みに使う。</summary>
        public float[] Erodibility;

        /// <summary>地表の状態（RegionSurfaceState.Enabled の時だけ作る）。露出（0〜1）。</summary>
        public float[] Exposure;

        // 通常地形は生物群の岩判定を頂点色まで保つ。砂岩は従来どおり法線も使う。
        public bool UsesVertexRock => MesaContactHeight == null;

        /// <summary>遠景で生物群を決めた傾き。地図の色が同じ4点を読み直さないために渡し、塗り終えたら捨てる（読んでいない升は NaN）。</summary>
        internal float[] FarGroundSlope;

        public float RockWeight(int index, float blend)
        {
            if (!UsesVertexRock) return blend;
            if (Exposure != null) return Exposure[index];
            // 地表シミュレーションが切の時も、色の濃淡は残しつつ
            // Color32 の丸めで生物群の判定が逆転しない範囲に収める。
            return Biome[index] == RegionBiome.Rock
                ? System.Math.Max(128f / 255f, blend)
                : System.Math.Min(127f / 255f, blend);
        }

        /// <summary>地表の状態（RegionSurfaceState.Enabled の時だけ作る）。土の厚さ（0〜2 m）。</summary>
        public float[] Soil;

        /// <summary>地表の状態（RegionSurfaceState.Enabled の時だけ作る）。崩れた土砂の厚さ（0〜6 m）。</summary>
        public float[] Debris;

        /// <summary>地表の状態（RegionSurfaceState.Enabled の時だけ作る）。湿り（0〜1）。</summary>
        public float[] Wetness;

        /// <summary>
        /// セルが属するエリアの番号（RegionArea.Id）。陸はどれかのエリアに入る。岸に近い海は最寄りの陸のエリアの番号を持ち
        /// （そのエリアの「沖」）、それより遠い海は 0（外洋）。
        /// </summary>
        public readonly byte[] Area;

        /// <summary>
        /// 水の流れ先のセル（海や地図の外へ出るなら -1）。川を作った時の向きをそのまま持つ。
        /// 拡大した地形で、川を広域の地図と同じ経路に通すために使う。拡大した地形のデータでは null。
        /// </summary>
        public int[] Downstream;

        /// <summary>
        /// 水面が各セルを覆う割合（0〜1）。拡大した地形だけが持ち、広域の地域では null（描画の時に流量から作る）。
        /// </summary>
        public float[] WaterCoverage;

        /// <summary>構造物が各セルを覆う割合（0〜1）。拡大した地形に構造物を置いた時だけ持つ。</summary>
        public float[] StructureCoverage;

        /// <summary>
        /// 崖の面にあたる度合い（0〜1）。地層の段を入れた拡大した地形（RegionDetailSpec.Strata）だけが持ち、それ以外は null。
        /// </summary>
        public float[] Cliff;

        /// <summary>
        /// 岩屑の斜面にあたる度合い（0〜1）。台地を入れた拡大した地形（RegionDetailSpec.Mesa）だけが持ち、それ以外は null。
        /// 崖の足もとで 1、斜面の裾で 0.5、その先の転石が届く範囲で 0 へ薄れる。岩を置く密度（RegionRockField）に使う。
        /// </summary>
        public float[] Talus;

        /// <summary>台地の帽子の岩（上面と崖）にあたるセルは 1。RegionDetailSpec.Mesa を入れた時だけ持つ。</summary>
        public byte[] Caprock;

        /// <summary>台地を作る窓での、帽子の砂岩と下の軟らかい層の境界標高（m）。材質に地形と同じ層準を渡す。</summary>
        public float[] MesaContactHeight;

        /// <summary>
        /// 崩落跡（台地を入れた 1 m 前後の格子の窓だけ。無ければ null）。RegionMesaWall.SiteStride 個ずつ並ぶ（並びは RegionMesaWall.Site*）。
        /// 壁の網（RegionMesaWall.Apply）が凹みと新しい面を刻み、RegionRockField が真下に崩れた岩の山を置く。
        /// </summary>
        public float[] MesaScarSites;

        // 土砂の場の地図（各 0〜1）。台地を入れ、土砂の場（RegionDetailSpec.Sediment）を流した窓だけが持ち、それ以外は null。
        // 材質の層を選ぶのに使う（色をそのまま描かない）。帽子の岩・水面のセルは 0。

        /// <summary>水が運べなくなってためた細かい土砂の厚さ（扇状地・谷底・溝の出口）。0.4 m で約 0.63。</summary>
        public float[] Deposit;

        /// <summary>水が床より上の岩屑の斜面を削った深さ（溝の底と壁）。0.4 m で約 0.63。</summary>
        public float[] Wear;

        /// <summary>土砂の通り道（運ばれている土砂の量、幅 1 m あたり）。溝と扇状地の流路で大きい。</summary>
        public float[] SedimentFlow;

        /// <summary>崖から落ちて崩れでたまった岩屑の厚さ（崖の落ち口の下の錐）。1.5 m で約 0.63。</summary>
        public float[] Scree;

        /// <summary>
        /// 岩屑の大きい岩の割合（分級、0〜1）。岩屑が崖の足もとから動いた距離で決まり、落ち口の下で小さく、斜面の裾とその先の転がり出しで大きい。
        /// 大きい岩を裾の先へ寄せる配置（RegionRockField）に使える。
        /// </summary>
        public float[] Coarse;

        public RegionDevelopment Development { get; internal set; }
        internal RegionPosition DevelopmentOrigin;

        public readonly List<RegionArea> Areas = new List<RegionArea>();

        public readonly List<RegionSite> Sites = new List<RegionSite>();

        /// <summary>進入可能な洞窟・ダンジョンの登録一覧。</summary>
        public readonly List<RegionDungeon> Dungeons = new List<RegionDungeon>();

        /// <summary>名前を持てる地物（地域そのもの・川・峰・湾）。規則から名前を付けた時（RegionNaming）に作る。</summary>
        public readonly List<RegionFeature> Features = new List<RegionFeature>();

        /// <summary>規則から名前を付けた時の記録（音の質感、語根の表、人物、問題）。付けていなければ null。</summary>
        public RegionNamingReport Naming;

        public float MaxHeight;
        public float LandFraction;

        public RegionData(RegionSpec spec)
        {
            Spec = spec;
            Resolution = spec.Resolution;
            SizeKm = spec.SizeKm;
            int count = Resolution * Resolution;
            Height = new float[count];
            Flow = new float[count];
            Temperature = new float[count];
            Moisture = new float[count];
            LakeDepth = new float[count];
            Biome = new RegionBiome[count];
            Area = new byte[count];
        }

        /// <summary>1 セルの一辺（m）。</summary>
        public float CellMeters
        {
            get { return SizeKm * 1000f / Resolution; }
        }

        public int Index(int x, int y)
        {
            return x + y * Resolution;
        }

        public bool IsLand(int index)
        {
            return Height[index] > 0f;
        }

        /// <summary>地図座標（0〜100）からセルへ。範囲外は端へ丸める。</summary>
        public int CellFromMap(float mapX, float mapY)
        {
            int x = (int)(mapX / MapUnits * Resolution);
            int y = (int)(mapY / MapUnits * Resolution);
            if (x < 0) x = 0; else if (x >= Resolution) x = Resolution - 1;
            if (y < 0) y = 0; else if (y >= Resolution) y = Resolution - 1;
            return Index(x, y);
        }

        public float MapXFromCell(int index)
        {
            return ((index % Resolution) + 0.5f) / Resolution * MapUnits;
        }

        public float MapYFromCell(int index)
        {
            return ((index / Resolution) + 0.5f) / Resolution * MapUnits;
        }

        /// <summary>地図座標 1 単位あたりの距離（km）。</summary>
        public float KmPerMapUnit
        {
            get { return SizeKm / MapUnits; }
        }

        public float HeightAtMap(float mapX, float mapY)
        {
            return Height[CellFromMap(mapX, mapY)];
        }

        public RegionBiome BiomeAtMap(float mapX, float mapY)
        {
            return Biome[CellFromMap(mapX, mapY)];
        }

        /// <summary>番号からエリアを引く。0 や範囲外は null。</summary>
        public RegionArea AreaById(int id)
        {
            return id >= 1 && id <= Areas.Count ? Areas[id - 1] : null;
        }

        /// <summary>番号からダンジョンを引く。無ければ null。</summary>
        public RegionDungeon DungeonById(int id)
        {
            for (int i = 0; i < Dungeons.Count; i++)
                if (Dungeons[i].Id == id) return Dungeons[i];
            return null;
        }

        /// <summary>その位置のエリア。外洋は null。海の上では、最寄りの陸のエリア（その沖）を返す。</summary>
        public RegionArea AreaAtMap(float mapX, float mapY)
        {
            return AreaById(Area[CellFromMap(mapX, mapY)]);
        }

        /// <summary>その位置の呼び名。陸は「北東の山地」、岸に近い海は「北東の山地の沖」、遠い海は「北の外洋」。</summary>
        public string PlaceNameAtMap(float mapX, float mapY)
        {
            int cell = CellFromMap(mapX, mapY);
            RegionArea area = AreaById(Area[cell]);
            if (area == null) return RegionAreaBuilder.Direction(mapX, mapY) + "の外洋";
            return Height[cell] > 0f ? area.Name : area.Name + "の沖";
        }
    }
}
