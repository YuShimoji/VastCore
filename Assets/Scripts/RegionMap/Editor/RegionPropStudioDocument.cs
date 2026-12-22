using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace Vastcore.RegionMap.Editor
{
    // Only splice the edited token. Re-serializing a JObject would also rewrite
    // unrelated numbers, escaped strings, whitespace and newline conventions.
    public sealed class RegionPropStudioDocument
    {
        static readonly Regex Tokens = new Regex(@"""(?:\\.|[^""\\])*""|[{}\[\],:]|[^\s{}\[\],:""]+");
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        public string Path { get; }
        public string Saved { get; private set; }
        public string Text { get; private set; }
        public bool Dirty => Text != Saved;
        readonly string bom;
        readonly Action<string> validate;

        public RegionPropStudioDocument(string path, Action<string> validate)
        {
            Path = path;
            this.validate = validate;
            var raw = Utf8.GetString(File.ReadAllBytes(path));
            bom = raw.StartsWith("\uFEFF", StringComparison.Ordinal) ? "\uFEFF" : "";
            Saved = Text = raw.Substring(bom.Length);
            validate(Text);
        }

        public void Reset() => Text = Saved;

        public void Set(object value, params object[] keys)
        {
            var replacement = JsonConvert.SerializeObject(value, Formatting.None);
            var tokens = Tokens.Matches(Text);
            int i = 0;
            string Token() => tokens[i].Value;
            void Skip()
            {
                int depth = 0;
                do
                {
                    var token = tokens[i++].Value;
                    if (token == "{" || token == "[") depth++;
                    if (token == "}" || token == "]") depth--;
                } while (depth > 0);
            }
            void Splice(int start, int end, string insert)
            {
                string next = Text.Substring(0, start) + insert + Text.Substring(end);
                validate(next);
                Text = next;
            }

            for (int k = 0; k < keys.Length; k++)
            {
                bool array = Token() == "[";
                if (!array && Token() != "{") throw new FormatException("JSON の階層が異なります。");
                i++;
                int index = 0;
                while (Token() != "]" && Token() != "}")
                {
                    object key = array ? (object)index : RegionJson.Parse(tokens[i++].Value);
                    if (!array) i++; // colon
                    if (key.Equals(keys[k])) break;
                    Skip();
                    index++;
                    if (Token() == ",") i++;
                }
                if (Token() == "}" || Token() == "]")
                {
                    int at = tokens[i - 1].Index + tokens[i - 1].Length;
                    if (array && keys[k].Equals(index) && k == keys.Length - 1)
                    {
                        Splice(at, at, (index > 0 ? ", " : "") + replacement);
                        return;
                    }
                    if (array || !(keys[k] is string field)) throw new IndexOutOfRangeException();
                    for (int j = keys.Length - 1; j > k; j--)
                        replacement = "{" + JsonConvert.SerializeObject((string)keys[j]) + ": " + replacement + "}";
                    Splice(at, at, (index > 0 ? ", " : "") + JsonConvert.SerializeObject(field) + ": " + replacement);
                    return;
                }
            }
            int begin = tokens[i].Index;
            Skip();
            Splice(begin, tokens[i - 1].Index + tokens[i - 1].Length, replacement);
        }

        public void CheckCurrent()
        {
            if (Utf8.GetString(File.ReadAllBytes(Path)) != bom + Saved)
                throw new IOException("外部で変更されました。再読込してください。\n" + Path);
        }

        void Replace(string next)
        {
            var temp = Path + "." + Guid.NewGuid().ToString("N") + "~";
            try
            {
                File.WriteAllBytes(temp, Utf8.GetBytes(bom + next));
                CheckCurrent();
                File.Replace(temp, Path, null);
                Saved = next;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // Save both documents as one undo step. Never undo over somebody else's edit.
        public static Action Save(params RegionPropStudioDocument[] documents)
        {
            var changed = documents.Where(d => d.Dirty).ToArray();
            var before = changed.Select(d => d.Saved).ToArray();
            var after = changed.Select(d => d.Text).ToArray();
            void Write(string[] next, string[] previous)
            {
                for (int i = 0; i < changed.Length; i++)
                {
                    changed[i].CheckCurrent();
                    changed[i].validate(next[i]);
                    if (changed[i].Saved != previous[i]) throw new IOException("保存内容が変わりました。");
                }
                int done = 0;
                try
                {
                    for (; done < changed.Length; done++) changed[done].Replace(next[done]);
                    foreach (var d in changed) d.CheckCurrent();
                }
                catch
                {
                    while (done > 0) { done--; changed[done].Replace(previous[done]); }
                    throw;
                }
            }
            Write(after, before);
            return () =>
            {
                Write(before, after);
                foreach (var d in changed) d.Reset();
            };
        }
    }
}
