using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Vastcore.RegionMap.Characters;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>キャラクターの編集1回ぶん。読み込み・複製・元に戻す・保存・破棄だけを持ち、画面は持たない。</summary>
    public sealed class CharacterStudioSession
    {
        public const string DefaultFolder = "Assets/Resources";
        private readonly string _folder;
        private readonly Stack<string> _undo = new Stack<string>();
        private string _saved, _shown;
        private object _group;

        public CharacterLibrary Library { get; private set; }
        public CharacterRecipe Current { get; private set; }
        /// <summary>まだファイルが無い（複製した直後）</summary>
        public bool IsNew { get { return _saved == null; } }
        public bool Dirty { get { return Current != null && _shown != _saved; } }
        public bool CanUndo { get { return _undo.Count > 0; } }

        public CharacterStudioSession(string resourcesFolder = DefaultFolder)
        {
            _folder = resourcesFolder;
            Reload(null);
        }

        public string PathOf(string id) { return Path.Combine(_folder, CharacterLibrary.RecipesFolder, id + ".json").Replace('\\', '/'); }

        public void Reload(string id)
        {
            Library = CharacterLibrary.FromFolder(_folder);
            if (id == null || !Library.Recipes.ContainsKey(id)) id = Library.Recipes.Keys.FirstOrDefault();
            if (id == null) { Current = null; return; }
            Select(id);
        }

        public void Select(string id)
        {
            _shown = _saved = Library.Recipes[id].ToJson();
            Take(_shown);
            _undo.Clear();
            _group = null;
        }

        /// <summary>今の姿を、別の名前のキャラクターとして始める。保存するまでファイルは作らない。</summary>
        public void Duplicate(string id, string label)
        {
            if (!Regex.IsMatch(id ?? "", "^[a-z][a-z0-9_]{1,39}$")) throw new ArgumentException("id は半角の小文字・数字・_ で、2〜40 字にしてください。");
            if (Library.Recipes.ContainsKey(id) || File.Exists(PathOf(id))) throw new ArgumentException("id " + id + " は使われています。");
            var copy = CharacterRecipe.FromJson(_shown);
            copy.id = id;
            copy.label = string.IsNullOrWhiteSpace(label) ? id : label.Trim();
            _saved = null;
            _shown = copy.ToJson();
            Take(_shown);
            _undo.Clear();
            _group = null;
        }

        /// <summary>変更する。同じ group が続く間（つまみを動かしている間）は、元に戻す1回ぶんにまとめる。</summary>
        public bool Edit(Action<CharacterRecipe> change, object group = null)
        {
            var next = CharacterRecipe.FromJson(_shown);
            change(next);
            string json = next.ToJson();
            if (json == _shown) return false;
            if (group == null || !Equals(group, _group)) _undo.Push(_shown);
            _group = group;
            _shown = json;
            Take(json);
            return true;
        }

        public void EndGroup() { _group = null; }

        public void Undo()
        {
            if (_undo.Count == 0) return;
            _shown = _undo.Pop();
            _group = null;
            Take(_shown);
        }

        public void Discard()
        {
            if (IsNew) { Reload(null); return; }
            Select(Current.id);
        }

        /// <summary>一時ファイルへ書いてから入れ替え、読み直して同じ内容だと確かめる。</summary>
        public string Save()
        {
            string path = PathOf(Current.id), temporary = path + ".tmp";
            if (IsNew && File.Exists(path)) throw new IOException(path + " は既にあります。");
            if (!IsNew && File.ReadAllText(path).Replace("\r\n", "\n") != _saved && Normal(File.ReadAllText(path)) != _saved)
                throw new IOException(path + " が外で書き換えられています。「変更を破棄」で読み直してください。");
            File.WriteAllText(temporary, _shown);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            Library = CharacterLibrary.FromFolder(_folder);
            if (Library.Recipes[Current.id].ToJson() != _shown) throw new IOException(path + " を読み直した内容が、保存した内容と違います。");
            _saved = _shown;
            return path;
        }

        private static string Normal(string json) { return CharacterRecipe.FromJson(json).ToJson(); }

        private void Take(string json) { Current = CharacterRecipe.FromJson(json); }
    }
}
