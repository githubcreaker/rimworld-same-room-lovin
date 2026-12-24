using System;
using System.Collections.Generic;
using System.Reflection;
using UnityStubs.Gui;

namespace SRLTest
{
    // Reads the text a draw puts on the screen. The game keeps none of it, so for that draw this stands in for the
    // engine's drawing interface, notes each text and where the middle of its rectangle lies on the screen, and passes
    // every call on. It can't pass on DrawPrimitives, which takes a span: a page that draws lines or shapes with GL
    // would log an error here. Public, as .NET derives a class from it at run time.
    public class TextRecorder : DispatchProxy
    {
        private IGuiBackend engine;
        private List<(string text, UnityEngine.Vector2 at)> texts;

        public static List<(string text, UnityEngine.Vector2 at)> Record(Action draw)
        {
            IGuiBackend was = GuiBackend.Current;
            IGuiBackend standIn = Create<IGuiBackend, TextRecorder>();
            TextRecorder recorder = (TextRecorder)(object)standIn;
            recorder.engine = was;
            recorder.texts = new List<(string text, UnityEngine.Vector2 at)>();
            GuiBackend.Current = standIn;
            try { draw(); }
            finally { GuiBackend.Current = was; }
            return recorder.texts;
        }

        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == nameof(IGuiBackend.DrawText))
                texts.Add(((string)args[1], engine.GuiToScreenPoint(((UnityEngine.Rect)args[0]).center)));
            return method.Invoke(engine, args);
        }
    }
}
