using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>1体ぶんの設定。体型・部品・色だけを持ち、形そのものは部品のデータ（CharacterPart）が持つ。</summary>
    public sealed class CharacterRecipe
    {
        public int version = 1;
        public string id = "";
        public string label = "";
        public CharacterBody body = new CharacterBody();
        /// <summary>スロット名 → 使う部品と合わせ</summary>
        public SortedDictionary<string, CharacterPartUse> parts = new SortedDictionary<string, CharacterPartUse>(StringComparer.Ordinal);
        /// <summary>「スロット.色の名前」→ #RRGGBB。書かない色は部品の既定</summary>
        public SortedDictionary<string, string> colors = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public string ToJson() { return JsonConvert.SerializeObject(this, Formatting.Indented).Replace("\r\n", "\n") + "\n"; }
        public static CharacterRecipe FromJson(string json) { return JsonConvert.DeserializeObject<CharacterRecipe>(json); }
    }

    /// <summary>共通の体の調整。1 が標準。長さは m。</summary>
    public sealed class CharacterBody
    {
        public float height = 1.6f;
        public float head = 1f;
        public float legs = 1f;
        public float shoulders = 1f;
        public float limbs = 1f;
    }

    public sealed class CharacterPartUse
    {
        public string part = "";
        public float width = 1f;
        public float length = 1f;
    }

    /// <summary>部品1つのデータ（Resources/Characters/Parts/*.json）。</summary>
    public sealed class CharacterPart
    {
        public string id = "";
        public string label = "";
        public string slot = "";
        /// <summary>この部品を着けた時に描かない体の区画（服の下からのめり込みを防ぐ）</summary>
        public string[] hides = Array.Empty<string>();
        /// <summary>この部品を着けた時の腕の振りの大きさ。腕を覆う外套は小さくする</summary>
        public float armSwing = 1f;
        public CharacterColor[] colors = Array.Empty<CharacterColor>();
        public CharacterShape[] shapes = Array.Empty<CharacterShape>();
    }

    public sealed class CharacterColor
    {
        public string key = "";
        public string label = "";
        public string value = "#808080";
    }

    /// <summary>
    /// 断面の連なりで表す形。断面は「骨の名前＋骨の上の位置 t＋ずれ」で書くので、体型を変えると服も付いてくる。
    /// 角度は度で、0 が正面、+90 が体の右（+X）、±180 が背面。左右対称の形は右（名前の末尾 R の骨）だけ書いて mirror にする。
    /// </summary>
    public sealed class CharacterShape
    {
        public string id = "";
        /// <summary>loft（面）・braid（三つ編み）・fringe（host の裾に並ぶ房）</summary>
        public string kind = "loft";
        public string region = "";
        public string color = "";
        public bool mirror;
        /// <summary>断面を水平に置く（胴・髪・外套）。false なら進む向きに直角（手足）</summary>
        public bool flat;
        /// <summary>断面の正面にする向き。front、up（靴のように前へ伸びる形）、side（肩ひものように前後へ回る形）</summary>
        public string face = "front";
        public bool rigid;
        public int sides = 20;
        public int sub = 4;
        public float gloss;
        public float outline = 1f;
        /// <summary>法線を球へ寄せる度合い（顔の影を滑らかにする）</summary>
        public float round;
        public CharacterRing[] rings = Array.Empty<CharacterRing>();
        /// <summary>残す角度の範囲 [始, 終]。前の開いた上着など</summary>
        public float[] arc;
        /// <summary>裾：角度 a までの長さの割合 v。a を 0 以上だけ書くと左右対称</summary>
        public CharacterHem[] hem;
        public CharacterHem[] start;
        public CharacterWave fold;
        public CharacterWave groove;
        public CharacterWave zig;
        public CharacterBump[] bumps;
        public CharacterSway sway;
        /// <summary>閉じる端: start・end・both</summary>
        public string cap = "";
        public int[] tex;
        /// <summary>正面 ±65 度に割り当てる絵の横幅の割合（顔だけ細かくする）</summary>
        public float focus;
        public CharacterPaint[] paint = Array.Empty<CharacterPaint>();
        // braid・fringe
        public float turns = 8f;
        /// <summary>fringe は裾の付け先。loft は、書くと付け先の hostAt の位置に付いて一緒に揺れる</summary>
        public string host = "";
        public float hostAt = 1f;
        public int count;
        public float size = 0.004f;
        public float drop = 0.05f;
    }

    public sealed class CharacterRing
    {
        public string b = "Hips";
        public float t, x, y, z;
        public float rx = 0.05f;
        /// <summary>前と後ろの半径。0 なら rx、zb が 0 なら zf</summary>
        public float zf, zb;
        /// <summary>超楕円の指数。2 で楕円、大きいほど四角い</summary>
        public float n = 2f;
        public float pitch;
        /// <summary>左右の手足の骨へ寄せる重み（骨の名前は R/L を付けずに書く）</summary>
        public string side;
        public float sw;
        public string b2;
        public float w;
    }

    /// <summary>角度 a での長さ。v は割合、h を書くと基準寸法の高さ（m）で決める</summary>
    public sealed class CharacterHem { public float a, v; public float? h; }
    public sealed class CharacterWave { public float n = 8f, depth = 0.005f, from, phase, shear; public float[] arc; }
    public sealed class CharacterBump { public float a, da = 10f, v, dv = 0.05f, h = 0.005f; }

    /// <summary>面の上に自動で置く、揺れる骨。count 本を角度で分け、at の位置に関節を置く。</summary>
    public sealed class CharacterSway
    {
        public int count = 8;
        public float[] at = { 0.4f, 0.7f, 1f };
        public float stiffness = 0.12f;
        public float drag = 0.25f;
        public float gravity = 0.4f;
        public float radius = 0.02f;
    }

    /// <summary>
    /// 形の表面に描く絵。a は角度の範囲、v は長さの割合の範囲（rel なら裾から上への距離 m）。
    /// view を書くと、その向きから見た平面の座標（m、体の基準寸法）で多角形・線・円を描く。
    /// </summary>
    public sealed class CharacterPaint
    {
        /// <summary>fill・grad・poly・line・disc・pattern・strands・halo・face</summary>
        public string op = "fill";
        public string color = "";
        /// <summary>0 より大きいと、色を置く代わりに下の色へ掛ける</summary>
        public float mul;
        public float[] a;
        public float[] v;
        public bool rel;
        /// <summary>v の代わりに、基準寸法の高さ（m）で範囲を書く</summary>
        public float[] h;
        public float glow;
        public string view;
        public float[] pts;
        public float width = 0.003f;
        public string name = "";
        public float repeat = 12f;
        public float opacity = 1f;
        public bool both;
    }

    public static class CharacterColors
    {
        public static bool TryParse(string text, out Color color)
        {
            color = Color.magenta;
            if (string.IsNullOrEmpty(text) || text[0] != '#' || text.Length != 7) return false;
            if (!uint.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint n)) return false;
            color = new Color(((n >> 16) & 255) / 255f, ((n >> 8) & 255) / 255f, (n & 255) / 255f, 1f);
            return true;
        }

        public static string Write(Color c) { return "#" + ColorUtility.ToHtmlStringRGB(c); }
    }
}
