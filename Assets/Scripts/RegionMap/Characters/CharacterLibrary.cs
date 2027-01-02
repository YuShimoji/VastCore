using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace Vastcore.RegionMap.Characters
{
    /// <summary>部品と1体ぶんの設定を読む。実行時は Resources、エディタは同じファイルを直接読む（保存直後の版を使うため）。</summary>
    public sealed class CharacterLibrary
    {
        public const string PartsFolder = "Characters/Parts";
        public const string RecipesFolder = "Characters/Recipes";
        public const string BodyPart = "body_common";

        /// <summary>画面に並べる順。body は共通の体なので選ばせない。</summary>
        public static readonly string[] Slots = { "hair", "headgear", "top", "outer", "bottom", "legs", "shoes", "back", "bag" };
        public static readonly string[] SlotLabels = { "髪", "頭の飾り", "上着", "羽織り", "下衣", "脚", "靴", "背負い物", "鞄" };

        public readonly SortedDictionary<string, CharacterPart> Parts = new SortedDictionary<string, CharacterPart>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, CharacterRecipe> Recipes = new SortedDictionary<string, CharacterRecipe>(StringComparer.Ordinal);

        public static CharacterLibrary FromResources()
        {
            var library = new CharacterLibrary();
            foreach (var asset in Resources.LoadAll<TextAsset>(PartsFolder)) library.AddPart(asset.text, asset.name);
            foreach (var asset in Resources.LoadAll<TextAsset>(RecipesFolder)) library.AddRecipe(asset.text, asset.name);
            return library;
        }

        public static CharacterLibrary FromFolder(string resourcesFolder)
        {
            var library = new CharacterLibrary();
            foreach (var path in Directory.GetFiles(Path.Combine(resourcesFolder, PartsFolder), "*.json").OrderBy(p => p, StringComparer.Ordinal))
                library.AddPart(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
            foreach (var path in Directory.GetFiles(Path.Combine(resourcesFolder, RecipesFolder), "*.json").OrderBy(p => p, StringComparer.Ordinal))
                library.AddRecipe(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
            return library;
        }

        private void AddPart(string json, string name)
        {
            CharacterPart part;
            try { part = JsonConvert.DeserializeObject<CharacterPart>(json); }
            catch (JsonException ex) { throw new FormatException("部品 " + name + " を読めない: " + ex.Message, ex); }
            if (part == null || part.id != name) throw new FormatException("部品 " + name + " の id がファイル名と違う");
            if (part.id != BodyPart && Array.IndexOf(Slots, part.slot) < 0) throw new FormatException("部品 " + name + " のスロット " + part.slot + " は無い");
            Parts.Add(part.id, part);
        }

        private void AddRecipe(string json, string name)
        {
            CharacterRecipe recipe;
            try { recipe = CharacterRecipe.FromJson(json); }
            catch (JsonException ex) { throw new FormatException("キャラクター " + name + " を読めない: " + ex.Message, ex); }
            if (recipe == null || recipe.id != name) throw new FormatException("キャラクター " + name + " の id がファイル名と違う");
            Recipes.Add(recipe.id, recipe);
        }

        /// <summary>体を先頭に、使う部品を（スロット、合わせ、部品）で並べる。</summary>
        public IEnumerable<(string slot, CharacterPartUse use, CharacterPart part)> Resolve(CharacterRecipe recipe)
        {
            yield return ("body", new CharacterPartUse { part = BodyPart }, Find(BodyPart));
            foreach (string slot in Slots)
            {
                if (!recipe.parts.TryGetValue(slot, out var use) || use == null || string.IsNullOrEmpty(use.part)) continue;
                var part = Find(use.part);
                if (part.slot != slot) throw new FormatException("部品 " + part.id + " は " + slot + " に着けられない");
                yield return (slot, use, part);
            }
        }

        private CharacterPart Find(string id)
        {
            if (!Parts.TryGetValue(id, out var part)) throw new KeyNotFoundException("部品 " + id + " が無い");
            return part;
        }

        public static Color ColorOf(CharacterRecipe recipe, string slot, CharacterPart part, string key)
        {
            if (CharacterColors.TryParse(key, out var literal)) return literal;
            if (recipe.colors.TryGetValue(slot + "." + key, out string text) && CharacterColors.TryParse(text, out var chosen)) return chosen;
            foreach (var color in part.colors)
                if (color.key == key && CharacterColors.TryParse(color.value, out var value)) return value;
            throw new KeyNotFoundException("部品 " + part.id + " に色 " + key + " が無い");
        }
    }
}
