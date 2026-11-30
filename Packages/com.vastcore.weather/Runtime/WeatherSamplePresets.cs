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
            Vector3 stormDrift = new Vector3(16f, 0f, -4f);

            var super = Form(WeatherShape.CumulonimbusSuper, new Vector3(1200f, 8400f, z),
                new Vector3(36500f, 16200f, 21000f), 3.8f, 1020f, 0xFFF5DB, 0x2C4263);
            super.FlowRadiansPerSecond = 0.30f;
            super.DriftMetersPerSecond = stormDrift;

            var cumulusLeft = Form(WeatherShape.CumulusField, new Vector3(-16200f, 2550f, z - 6200f),
                new Vector3(9000f, 3800f, 6400f), 3.20f, 620f, 0xFFF5DB, 0x334D70);
            cumulusLeft.FlowRadiansPerSecond = 0.20f;
            cumulusLeft.DriftMetersPerSecond = new Vector3(10f, 0f, -3f);

            var cumulusRight = Form(WeatherShape.CumulusField, new Vector3(16800f, 2650f, z - 4200f),
                new Vector3(9600f, 3900f, 6600f), 3.20f, 640f, 0xFFF5DB, 0x334D70);
            cumulusRight.FlowRadiansPerSecond = 0.20f;
            cumulusRight.DriftMetersPerSecond = new Vector3(10f, 0f, -3f);

            preset.Volumes = new[] { super, cumulusLeft, cumulusRight };
            preset.Rain = new WeatherRainCell
            {
                Intensity = ridge ? 0.45f : 0.92f,
                CenterAtGroundMeters = new Vector3(-2200f, 15f, z - 800f),
                RadiusMeters = new Vector2(3600f, 3800f),
                DriftMetersPerSecond = stormDrift,
                CloudBaseMeters = 2850f,
                CurtainExtinctionPerKilometer = 1.65f,
                CurtainColor = Tone(0x3D5266),
                LightningIntervalSeconds = 22f
            };
            preset.AerialHaze = Tone(0x92B5D1);
            preset.HazePerKilometer = ridge ? 0.011f : 0.009f;
            preset.VolumeSteps = 84;
        }

        private static void Roll(WeatherPreset preset)
        {
            var lead = Form(WeatherShape.RollCloud, new Vector3(0f, 675f, 2650f),
                new Vector3(106000f, 1280f, 2000f), 4.60f, 260f, 0xFFD9B0, 0x22334C);
            var follower = Form(WeatherShape.RollCloud, new Vector3(-3710f, 654f, 7550f),
                new Vector3(94000f, 1060f, 1560f), 3.40f, 274f, 0xF5C9AA, 0x2A3C56);
            lead.YawDegrees = -26f;
            follower.YawDegrees = -26f;
            lead.DriftMetersPerSecond = new Vector3(5.26f, 0f, -10.79f);
            follower.DriftMetersPerSecond = lead.DriftMetersPerSecond;
            lead.FlowRadiansPerSecond = 0.32f;
            follower.FlowRadiansPerSecond = 0.24f;
            preset.Volumes = new[] { follower, lead };
            preset.AerialHaze = Tone(0x8C96A6);
            preset.HazePerKilometer = 0.032f;
            preset.VolumeSteps = 56;
        }

        private static void CloudBands(WeatherPreset preset)
        {
            var lower = Form(WeatherShape.Lenticular, new Vector3(-2300f, 1990f, 8180f),
                new Vector3(7800f, 940f, 2830f), 3.80f, 415f, 0xFFD8B8, 0x354463);
            var middle = Form(WeatherShape.Lenticular, new Vector3(300f, 2900f, 11000f),
                new Vector3(9400f, 1080f, 2950f), 3.10f, 530f, 0xF5C4AC, 0x324362);
            var upper = Form(WeatherShape.Lenticular, new Vector3(2950f, 4190f, 14500f),
                new Vector3(8200f, 1120f, 2800f), 3.15f, 510f, 0xF8C5AC, 0x2F4260);
            lower.YawDegrees = -5f;
            middle.YawDegrees = 15f;
            upper.YawDegrees = 22f;
            lower.FlowRadiansPerSecond = 0.28f;
            middle.FlowRadiansPerSecond = -0.34f;
            upper.FlowRadiansPerSecond = 0.20f;
            preset.Volumes = new[] { upper, middle, lower };
            preset.AerialHaze = Tone(0x8B93A4);
            preset.HazePerKilometer = 0.018f;
            preset.VolumeSteps = 52;
        }

        private static void Supercell(WeatherPreset preset)
        {
            var updraft = Form(WeatherShape.RotatingUpdraft, new Vector3(-4660f, 6200f, 22900f),
                new Vector3(16400f, 12400f, 13000f), 3.60f, 940f, 0xC9D5E0, 0x16202C);
            var wall = Form(WeatherShape.Anvil, new Vector3(-7240f, 1960f, 21600f),
                new Vector3(11000f, 2900f, 7400f), 4.40f, 735f, 0x99A9B8, 0x121A24);
            var anvil = Form(WeatherShape.Anvil, new Vector3(3200f, 10880f, 24600f),
                new Vector3(25400f, 3400f, 13400f), 2.75f, 1150f, 0xE2E6EA, 0x263547);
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
                CurtainExtinctionPerKilometer = 0.95f,
                CurtainColor = Tone(0x455868),
                LightningIntervalSeconds = 17f
            };
            preset.AerialHaze = Tone(0x7B878F);
            preset.HazePerKilometer = 0.010f;
            preset.VolumeSteps = 60;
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
