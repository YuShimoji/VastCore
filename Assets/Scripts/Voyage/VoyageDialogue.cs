using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.Voyage
{
    /// <summary>
    /// 会話の台本（Resources/Voyage/Dialogue/&lt;id&gt;.json）。差し替えはこのファイルを書き換えるだけでよい。
    /// 節（node）は台詞の列と、その後の選択肢か次の節を持つ。
    /// ifFlag: その旗が無ければ elseNode へ移る。setFlag: 節に入った時に立てる旗。
    /// action: 節に入った時・選択肢を選んだ時に動かす命令（「;」で区切る。VoyageFlow.RunAction が受ける）。
    /// 台詞の中の {discovered} {total} {remaining} {buggy} {loiter} {music} は、今の値に置き換える。
    /// </summary>
    [Serializable]
    public sealed class DialogueFile
    {
        public string speaker;
        public string start = "root";
        public List<DialogueNode> nodes = new List<DialogueNode>();
    }

    [Serializable]
    public sealed class DialogueNode
    {
        public string id;
        public string ifFlag;
        public string ifNotFlag;
        public string elseNode;
        public string setFlag;
        public string action;
        public List<string> lines = new List<string>();
        public List<DialogueChoice> choices = new List<DialogueChoice>();
        public string next;
    }

    [Serializable]
    public sealed class DialogueChoice
    {
        public string text;
        public string next;
        public string action;
        public string ifFlag;
        public string ifNotFlag;
    }

    /// <summary>台本を 1 行ずつ進める。表示は持たない（VoyageScreens の会話の画面が読む）。</summary>
    public sealed class DialogueRunner
    {
        private readonly Func<string, bool> _hasFlag;
        private readonly Action<string> _setFlag;
        private readonly Action<string> _runAction;
        private readonly Func<string, string> _substitute;
        private readonly Dictionary<string, DialogueNode> _nodes = new Dictionary<string, DialogueNode>();
        private readonly List<DialogueChoice> _visible = new List<DialogueChoice>();
        private DialogueNode _node;
        private int _line;
        private VoyageNarrativeRuntime _narrative;

        public DialogueRunner(Func<string, bool> hasFlag, Action<string> setFlag, Action<string> runAction, Func<string, string> substitute)
        {
            _hasFlag = hasFlag;
            _setFlag = setFlag;
            _runAction = runAction;
            _substitute = substitute;
        }

        public bool IsNarrativeDynamic { get { return _narrative != null && !Finished; } }
        public VoyageNarrativeRuntime Narrative { get { return _narrative; } }
        public string Speaker { get; private set; }
        public string Line { get; private set; }
        public bool Finished { get; private set; } = true;
        public bool AtChoices
        {
            get { return _narrative != null ? _narrative.AtChoices : (!Finished && _node != null && _line >= _node.lines.Count && _visible.Count > 0); }
        }
        public IReadOnlyList<DialogueChoice> Choices { get { return _visible; } }
        public int ChoiceCount { get { return _narrative != null ? _narrative.ChoiceCount : _visible.Count; } }
        public string ChoiceText(int index)
        {
            return _narrative != null ? _narrative.ChoiceText(index) : Substitute(_visible[index].text);
        }

        private static readonly Dictionary<string, DialogueFile> s_cache = new Dictionary<string, DialogueFile>();

        public static DialogueFile Load(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            DialogueFile cached;
            if (s_cache.TryGetValue(id, out cached)) return cached;
            TextAsset asset = Resources.Load<TextAsset>("Voyage/Dialogue/" + id);
            if (asset == null) return null;
            try
            {
                cached = JsonUtility.FromJson<DialogueFile>(asset.text);
                if (cached != null) s_cache[id] = cached;
                return cached;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voyage] 会話の台本を読めませんでした（" + id + "）: " + e.Message);
                return null;
            }
        }

        public bool BeginNarrative(VoyageNarrativeRuntime runtime, string speakerFallback)
        {
            _nodes.Clear();
            _visible.Clear();
            _node = null;
            _narrative = runtime;
            if (runtime == null || runtime.Finished)
            {
                Finished = true;
                return false;
            }
            Speaker = string.IsNullOrEmpty(runtime.Speaker) ? speakerFallback : runtime.Speaker;
            Line = runtime.Line;
            Finished = false;
            return true;
        }

        public bool Begin(DialogueFile file, string speakerFallback)
        {
            _narrative = null;
            _nodes.Clear();
            if (file == null || file.nodes == null || file.nodes.Count == 0) return false;
            foreach (DialogueNode n in file.nodes)
                if (n != null && !string.IsNullOrEmpty(n.id)) _nodes[n.id] = n;
            Speaker = string.IsNullOrEmpty(file.speaker) ? speakerFallback : file.speaker;
            Finished = false;
            Enter(string.IsNullOrEmpty(file.start) ? "root" : file.start, 0);
            return !Finished;
        }

        private void Enter(string id, int depth)
        {
            DialogueNode node;
            if (depth > 16 || string.IsNullOrEmpty(id) || !_nodes.TryGetValue(id, out node))
            {
                End();
                return;
            }
            if (!string.IsNullOrEmpty(node.ifFlag) && !_hasFlag(node.ifFlag))
            {
                Enter(node.elseNode, depth + 1);
                return;
            }
            if (!string.IsNullOrEmpty(node.ifNotFlag) && _hasFlag(node.ifNotFlag))
            {
                Enter(node.elseNode, depth + 1);
                return;
            }
            _node = node;
            _line = 0;
            if (!string.IsNullOrEmpty(node.setFlag)) _setFlag(node.setFlag);
            if (!string.IsNullOrEmpty(node.action)) _runAction(node.action);
            RefreshChoices();
            if (node.lines == null || node.lines.Count == 0)
            {
                if (_visible.Count == 0) Continue(depth + 1);
                else Line = Line ?? "";
                return;
            }
            Line = Substitute(node.lines[0]);
        }

        private void RefreshChoices()
        {
            _visible.Clear();
            if (_node == null || _node.choices == null) return;
            foreach (DialogueChoice c in _node.choices)
            {
                if (c == null) continue;
                if (!string.IsNullOrEmpty(c.ifFlag) && !_hasFlag(c.ifFlag)) continue;
                if (!string.IsNullOrEmpty(c.ifNotFlag) && _hasFlag(c.ifNotFlag)) continue;
                _visible.Add(c);
            }
        }

        /// <summary>次の台詞へ。台詞が尽きたら、選択肢を出すか次の節へ移る。</summary>
        public void Advance()
        {
            if (_narrative != null)
            {
                _narrative.Advance();
                Speaker = _narrative.Speaker;
                Line = _narrative.Line;
                Finished = _narrative.Finished;
                return;
            }
            if (Finished || _node == null) return;
            if (AtChoices) return;
            _line++;
            if (_line < _node.lines.Count)
            {
                Line = Substitute(_node.lines[_line]);
                return;
            }
            if (_visible.Count > 0) return;
            Continue(0);
        }

        /// <summary>今の台詞が最後の台詞で、この後に選択肢が出るか（選択肢を台詞と一緒に見せる）。</summary>
        public bool ChoicesFollowLine
        {
            get { return _narrative != null ? _narrative.ChoicesFollowLine : (!Finished && _node != null && _visible.Count > 0 && _line >= _node.lines.Count - 1); }
        }

        private void Continue(int depth)
        {
            if (!string.IsNullOrEmpty(_node.next)) Enter(_node.next, depth + 1);
            else End();
        }

        public void Choose(int index)
        {
            if (_narrative != null)
            {
                _narrative.Choose(index);
                Speaker = _narrative.Speaker;
                Line = _narrative.Line;
                Finished = _narrative.Finished;
                return;
            }
            if (Finished || index < 0 || index >= _visible.Count) return;
            DialogueChoice c = _visible[index];
            VoyageNarrativeRuntime prevNarrative = _narrative;
            if (!string.IsNullOrEmpty(c.action)) _runAction(c.action);
            if (_narrative != prevNarrative && _narrative != null) return;
            if (string.IsNullOrEmpty(c.next) || c.next == "end") End();
            else Enter(c.next, 0);
        }

        public void End()
        {
            if (_narrative != null)
            {
                _narrative.End();
                _narrative = null;
            }
            Finished = true;
            _node = null;
            _visible.Clear();
        }

        private string Substitute(string text)
        {
            return _substitute != null && text != null ? _substitute(text) : text;
        }
    }
}
