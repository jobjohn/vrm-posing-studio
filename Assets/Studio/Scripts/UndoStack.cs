using System;
using System.Collections.Generic;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>
    /// 操作の直前の状態を積んでおく取り消し履歴。状態の取り出しと書き戻しは StudioApp が渡す（ポーズと追加した物体）。
    /// スライダーのように値が連続で変わる操作は、同じ key で 1 秒以内なら 1 回分にまとめる。
    /// 操作の名前（label）を一緒に覚え、編集メニューに「元に戻す: 移動」のように出す
    /// </summary>
    public sealed class UndoStack
    {
        const int Limit = 200;
        const float CoalesceSeconds = 1f;

        struct Entry
        {
            public object State;
            public string Label;
        }

        readonly Func<object> capture;
        readonly Action<object> restore;
        readonly LinkedList<Entry> undo = new LinkedList<Entry>();
        readonly Stack<Entry> redo = new Stack<Entry>();
        string lastKey;
        float lastTime;

        public UndoStack(Func<object> capture, Action<object> restore)
        {
            this.capture = capture;
            this.restore = restore;
        }

        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;
        /// <summary>状態が変わるたびに増える番号（保存してから変わったかを見る用）</summary>
        public int Version { get; private set; }

        /// <summary>次に元に戻す操作の名前（名前がなければ null）</summary>
        public string UndoLabel => undo.Count > 0 ? undo.Last.Value.Label : null;
        /// <summary>次にやり直す操作の名前（名前がなければ null）</summary>
        public string RedoLabel => redo.Count > 0 ? redo.Peek().Label : null;

        public void Record(string key = null, string label = null) => Push(null, key, label);

        /// <summary>変わる前の状態 state を積む（null なら今の状態）。変わったことを後から見つけたとき用</summary>
        public void Push(object state, string key = null, string label = null)
        {
            var now = Time.unscaledTime;
            if (key != null && key == lastKey && now - lastTime < CoalesceSeconds)
            {
                lastTime = now;
                Version++;
                return;
            }
            lastKey = key;
            lastTime = now;
            undo.AddLast(new Entry { State = state ?? capture(), Label = label });
            Version++;
            if (undo.Count > Limit) undo.RemoveFirst();
            redo.Clear();
        }

        /// <summary>直前の Record を取り消す（G/R/S をキャンセルしたとき、何も変わっていないので履歴に残さない）</summary>
        public void DiscardLast()
        {
            if (undo.Count > 0)
            {
                undo.RemoveLast();
                Version--;
            }
            lastKey = null;
        }

        /// <summary>連続操作のまとまりを切る（次の Record は必ず新しい履歴になる）</summary>
        public void Break() => lastKey = null;

        /// <summary>元に戻す。戻した操作の名前を label に（名前がなければ null）</summary>
        public bool Undo(out string label)
        {
            label = null;
            if (undo.Count == 0) return false;
            var e = undo.Last.Value;
            undo.RemoveLast();
            redo.Push(new Entry { State = capture(), Label = e.Label });
            Version++;
            restore(e.State);
            lastKey = null;
            label = e.Label;
            return true;
        }

        public bool Undo() => Undo(out _);

        /// <summary>やり直す。やり直した操作の名前を label に（名前がなければ null）</summary>
        public bool Redo(out string label)
        {
            label = null;
            if (redo.Count == 0) return false;
            var e = redo.Pop();
            undo.AddLast(new Entry { State = capture(), Label = e.Label });
            Version++;
            restore(e.State);
            lastKey = null;
            label = e.Label;
            return true;
        }

        public bool Redo() => Redo(out _);

        public void Clear()
        {
            undo.Clear();
            redo.Clear();
            lastKey = null;
        }
    }
}
