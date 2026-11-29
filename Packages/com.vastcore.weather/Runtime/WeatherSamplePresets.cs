using UnityEngine;

namespace Vastcore.Weather
{
    public enum WeatherSampleSite
    {
        StreetThunderstorm,
        MountainValleyFog,
        CumulonimbusAcrossSea,
        CumulonimbusBeyondRidge,
        MorningGlory,
        RidgeCloudBands,
        GreatPlainsSupercell
    }

    public static class WeatherSamplePresets
    {
        public static WeatherPreset Create(WeatherSampleSite site) => Create(site, false);

        internal static WeatherPreset Create(WeatherSampleSite site, bool legacyValley)
        {
            var preset = ScriptableObject.CreateInstance<WeatherPreset>();
            preset.name = site.ToString();
            preset.hideFlags = HideFlags.DontSave;
            preset.VolumeSteps = 32;

            switch (site)
            {
                case WeatherSampleSite.StreetThunderstorm:
                    Street(preset);
                    break;
                case WeatherSampleSite.MountainValleyFog:
                    if (legacyValley)
                        OriginalFog(preset);
                    else
                        ValleyFog(preset);
                    break;
                case WeatherSampleSite.CumulonimbusAcrossSea:
                    Cumulonimbus(preset, false);
                    break;
                case WeatherSampleSite.CumulonimbusBeyondRidge:
                    Cumulonimbus(preset, true);
                    break;
                case WeatherSampleSite.MorningGlory:
                    Roll(preset);
                    break;
                case WeatherSampleSite.RidgeCloudBands:
                    CloudBands(preset);
                    break;
                case WeatherSampleSite.GreatPlainsSupercell:
                    Supercell(preset);
                    break;
            }
            return preset;
        }

        private static void Street(WeatherPreset preset)
        {
            Vector3 motion = new Vector3(10f, 0f, -13f);
            WeatherVolume lower = Form(WeatherShape.Anvil, new Vector3(-340f, 1720f, 1200f),
                new Vector3(4700f, 1250f, 3900f), 4.4f, 300f, 0xA8B8C8, 0x3A4555);
            WeatherVolume tower = Form(WeatherShape.Tower, new Vector3(-890f, 3800f, 2250f),
                new Vector3(3600f, 5900f, 3600f), 3.6f, 400f, 0xBBCBDD, 0x3D4B5F);
            lower.DriftMetersPerSecond = motion;
            lower.FlowRadiansPerSecond = 0.16f;
            tower.DriftMetersPerSecond = motion;
            tower.FlowRadiansPerSecond = 0.22f;
            preset.Volumes = new[] { tower, lower };
            preset.Rain = new WeatherRainCell
            {
                Intensity = 1f,
                CenterAtGroundMeters = new Vector3(-415f, 0f, 562f),
                RadiusMeters = new Vector2(133f, 310f),
                DriftMetersPerSecond = motion,
                WindMetersPerSecond = new Vector2(2.9f, -1.3f),
                CloudBaseMeters = 1320f,
                StartSeconds = 6f,
                DryOutSeconds = 145f,
                LightningIntervalSeconds = 14f,
                CurtainExtinctionPerKilometer = 3.3f,
                CurtainColor = Tone(0x879AA9)
            };
            preset.AerialHaze = Tone(0x9AAAB8);
            preset.HazePerKilometer = 0.11f;
            preset.VolumeSteps = 44;
        }

        private static void OriginalFog(WeatherPreset preset)
        {
            WeatherVolume bank = Form(WeatherShape.ValleyFog, new Vector3(325f, 207f, 3560f),
                new Vector3(6700f, 445f, 11700f), 1.7f, 380f, 0xDDD7CB, 0x829DAF);
            bank.FlowRadiansPerSecond = 0.016f;
            WeatherVolume further = Form(WeatherShape.ValleyFog, new Vector3(350f, 299f, 11300f),
                new Vector3(10400f, 624f, 13100f), 1.30f, 620f, 0xDFDBD4, 0x91A4B3);
            further.FlowRadiansPerSecond = 0.011f;
            preset.Volumes = new[] { further, bank };
            preset.AerialHaze = Tone(0xB3B8B6);
            preset.HazePerKilometer = 0.018f;
        }

        private static void ValleyFog(WeatherPreset preset)
        {
            WeatherVolume bank = Form(WeatherShape.StratifiedFog, new Vector3(-140f, 154f, 5190f),
                new Vector3(5600f, 356f, 17350f), 7.1f, 365f, 0xE4E0D5, 0xA1B1BF);
            bank.FlowRadiansPerSecond = 0.012f;
            preset.Volumes = new[] { bank };
            preset.AerialHaze = Tone(0xA3B1BF);
            preset.HazePerKilometer = 0.030f;
        }

        private static void Cumulonimbus(WeatherPreset preset, bool ridge)
        {
            float z = ridge ? 26900f : 36800f;
            Vector3 stormDrift = new Vector3(14f, 0f, -4f);

            var tower = Form(WeatherShape.Tower, new Vector3(-1900f, 7950f, z),
                new Vector3(15800f, 15800f, 12800f), 3.10f, 920f, 0xFFF5E2, 0x425A78);
            tower.FlowRadiansPerSecond = 0.28f;
            tower.DriftMetersPerSecond = stormDrift;

            var anvil = Form(WeatherShape.Anvil, new Vector3(5800f, 12450f, z + 600f),
                new Vector3(26400f, 4800f, 12800f), 1.95f, 860f, 0xFFF6E6, 0x465F7D);
            anvil.FlowRadiansPerSecond = 0.42f;
            anvil.DriftMetersPerSecond = new Vector3(24f, 0f, -4f);

            var feeder = Form(WeatherShape.Tower, new Vector3(-7600f, 5200f, z - 2800f),
                new Vector3(8800f, 8800f, 7800f), 2.85f, 760f, 0xFFF3DE, 0x445D7B);
            feeder.FlowRadiansPerSecond = 0.32f;
            feeder.DriftMetersPerSecond = new Vector3(12f, 0f, -4f);

            var cumulusLeft = Form(WeatherShape.CumulusField, new Vector3(-13500f, 2600f, z - 6200f),
                new Vector3(8600f, 3600f, 6200f), 2.65f, 650f, 0xFFF3DC, 0x4B6482);
            cumulusLeft.FlowRadiansPerSecond = 0.18f;
            cumulusLeft.DriftMetersPerSecond = new Vector3(10f, 0f, -3f);

            var cumulusRight = Form(WeatherShape.CumulusField, new Vector3(14800f, 2750f, z - 4500f),
                new Vector3(9200f, 3700f, 6400f), 2.65f, 670f, 0xFFF3DC, 0x4B6482);
            cumulusRight.FlowRadiansPerSecond = 0.18f;
            cumulusRight.DriftMetersPerSecond = new Vector3(10f, 0f, -3f);

            preset.Volumes = new[] { anvil, tower, feeder, cumulusLeft, cumulusRight };
            preset.Rain = new WeatherRainCell
            {
                Intensity = ridge ? 0.34f : 0.85f,
                CenterAtGroundMeters = new Vector3(-1600f, 15f, z - 700f),
                RadiusMeters = new Vector2(2700f, 3200f),
                DriftMetersPerSecond = stormDrift,
                CloudBaseMeters = 2650f,
                CurtainExtinctionPerKilometer = 2.0f,
                CurtainColor = Tone(0x39495B),
                LightningIntervalSeconds = 22f
            };
            preset.AerialHaze = Tone(0xA4BDCF);
            preset.HazePerKilometer = ridge ? 0.013f : 0.010f;
            preset.VolumeSteps = 60;
        }

        private static void Roll(WeatherPreset preset)
        {
            var lead = Form(WeatherShape.RollCloud, new Vector3(0f, 675f, 2650f),
                new Vector3(106000f, 1220f, 1950f), 3.80f, 260f, 0xFFE2C6, 0x4A607D);
            var follower = Form(WeatherShape.RollCloud, new Vector3(-3710f, 654f, 7550f),
                new Vector3(94000f, 1020f, 1520f), 2.75f, 274f, 0xF5D5C0, 0x566B88);
            lead.YawDegrees = -26f;
            follower.YawDegrees = -26f;
            lead.DriftMetersPerSecond = new Vector3(5.26f, 0f, -10.79f);
            follower.DriftMetersPerSecond = lead.DriftMetersPerSecond;
            lead.FlowRadiansPerSecond = 0.28f;
            follower.FlowRadiansPerSecond = 0.22f;
            preset.Volumes = new[] { follower, lead };
            preset.AerialHaze = Tone(0xB5ADAB);
            preset.HazePerKilometer = 0.040f;
            preset.VolumeSteps = 48;
        }

        private static void CloudBands(WeatherPreset preset)
        {
            var lower = Form(WeatherShape.Lenticular, new Vector3(-2300f, 1990f, 8180f),
                new Vector3(7800f, 920f, 2830f), 3.10f, 415f, 0xFFE1C9, 0x6F7894);
            var middle = Form(WeatherShape.Lenticular, new Vector3(300f, 2900f, 11000f),
                new Vector3(9400f, 1060f, 2950f), 2.50f, 530f, 0xF4CDBB, 0x687996);
            var upper = Form(WeatherShape.Lenticular, new Vector3(2950f, 4190f, 14500f),
                new Vector3(8200f, 1100f, 2800f), 2.55f, 510f, 0xF8CEB8, 0x657A96);
            lower.YawDegrees = -5f;
            middle.YawDegrees = 15f;
            upper.YawDegrees = 22f;
            lower.FlowRadiansPerSecond = 0.28f;
            middle.FlowRadiansPerSecond = -0.34f;
            upper.FlowRadiansPerSecond = 0.20f;
            preset.Volumes = new[] { upper, middle, lower };
            preset.AerialHaze = Tone(0xACA9AD);
            preset.HazePerKilometer = 0.021f;
            preset.VolumeSteps = 48;
        }

        private static void Supercell(WeatherPreset preset)
        {
            var updraft = Form(WeatherShape.RotatingUpdraft, new Vector3(-4660f, 6200f, 22900f),
                new Vector3(16400f, 12400f, 13000f), 2.75f, 940f, 0xB2BECC, 0x26313E);
            var wall = Form(WeatherShape.Anvil, new Vector3(-7240f, 1960f, 21600f),
                new Vector3(11000f, 2900f, 7400f), 3.55f, 735f, 0x93A3B3, 0x222C38);
            var anvil = Form(WeatherShape.Anvil, new Vector3(3200f, 10880f, 24600f),
                new Vector3(25400f, 3200f, 13400f), 2.05f, 1150f, 0xD5D9DC, 0x3D4F63);
            Vector3 drift = new Vector3(11f, 0f, -5f);
            anvil.DriftMetersPerSecond = new Vector3(16f, 0f, -5f);
            anvil.FlowRadiansPerSecond = 0.24f;
            updraft.DriftMetersPerSecond = drift;
            updraft.FlowRadiansPerSecond = 0.34f;
            wall.DriftMetersPerSecond = drift;
            wall.FlowRadiansPerSecond = 0.18f;
            preset.Volumes = new[] { anvil, updraft, wall };
            preset.Rain = new WeatherRainCell
            {
                Intensity = 0.96f,
                CenterAtGroundMeters = new Vector3(4880f, 0f, 23750f),
                RadiusMeters = new Vector2(5650f, 5150f),
                DriftMetersPerSecond = drift,
                WindMetersPerSecond = new Vector2(12f, -3.0f),
                CloudBaseMeters = 7150f,
                CurtainExtinctionPerKilometer = 0.85f,
                CurtainColor = Tone(0x526778),
                LightningIntervalSeconds = 17f
            };
            preset.AerialHaze = Tone(0xA3A79F);
            preset.HazePerKilometer = 0.011f;
            preset.VolumeSteps = 52;
        }

        private static WeatherVolume Form(WeatherShape shape, Vector3 center, Vector3 size,
            float extinction, float detail, int light, int shade)
        {
            return new WeatherVolume
            {
                Shape = shape,
                CenterMeters = center,
                SizeMeters = size,
                ExtinctionPerKilometer = extinction,
                DetailSizeMeters = detail,
                SunlitColor = Tone(light),
                ShadeColor = Tone(shade)
            };
        }

        internal static Color Tone(int rgb) =>
            new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }
}
