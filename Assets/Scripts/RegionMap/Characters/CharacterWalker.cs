using System;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>
    /// 徒歩の体に着せるキャラクターの指定。指定が無ければ今までの体のまま。
    /// 起動引数 -character &lt;id&gt;、またはキャラクターエディタの「徒歩で試す」（環境変数。再生に入る時の読み直しでも消えない）。
    /// </summary>
    public static class CharacterWalker
    {
        public const string Variable = "VASTCORE_CHARACTER";

        public static string Requested()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-character") return args[i + 1];
            return Environment.GetEnvironmentVariable(Variable) ?? "";
        }

        /// <summary>parent の下に組む。id が空の時と組めない時は null。</summary>
        public static CharacterRig Build(string id, Transform parent)
        {
            if (string.IsNullOrEmpty(id)) return null;
            try
            {
                var library = CharacterLibrary.FromResources();
                if (!library.Recipes.TryGetValue(id, out var recipe)) throw new ArgumentException("キャラクター " + id + " が無い");
                return CharacterBuilder.Build(library, recipe, parent);
            }
            catch (Exception ex)
            {
                Debug.LogError("[Character] " + id + " を着せられないため、今までの体で歩く: " + ex.Message);
                return null;
            }
        }
    }
}
