using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace NativePrompt.Editor
{
    internal static class EditorPreviewBidirectionalText
    {
        private const byte DefaultLeftToRight = 0xfe;
        private const uint ShapeArabicLetters = 8;
        private const ushort KeepBaseCombining = 1;
        private const ushort MirrorPunctuation = 2;
        private const ushort RemoveBidiControls = 8;

        private static readonly Lazy<Icu> Library = new Lazy<Icu>(Icu.Load);

        internal static void SetText(TextElement element, string text)
        {
            if (!NeedsBidirectionalLayout(text) || Library.Value == null)
            {
                element.text = text;
                return;
            }

            // Native prompts display plain text. Markup would also be reordered by ICU.
            element.enableRichText = false;
            element.languageDirection = LanguageDirection.LTR;
            element.style.unityTextGenerator = TextGeneratorType.Standard;
            element.text = ToVisualOrder(text);
            EditorPreviewMarkedArabic.Attach(element, text);

            // UI Toolkit's standard generator wraps left to right. Choose breaks in logical
            // order first so that the beginning of an RTL paragraph stays on the first line.
            float lastWidth = 0;
            element.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                float width = element.contentRect.width;
                if (width <= 0 || Mathf.Approximately(lastWidth, width) ||
                    element.resolvedStyle.whiteSpace != WhiteSpace.Normal)
                {
                    return;
                }

                lastWidth = width;
                element.text = ToVisualOrder(text, line =>
                    element.MeasureTextSize(
                        line, 0, VisualElement.MeasureMode.Undefined,
                        0, VisualElement.MeasureMode.Undefined).x <= width);
            });
        }

        internal static string ToVisualOrder(string text, Func<string, bool> fits = null)
        {
            Icu icu = Library.Value;
            if (icu == null)
            {
                return text;
            }

            string[] paragraphs = text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace('\u2028', '\n').Replace('\u2029', '\n').Split('\n');
            for (int i = 0; i < paragraphs.Length; i++)
            {
                if (NeedsBidirectionalLayout(paragraphs[i]))
                {
                    paragraphs[i] = ReorderParagraph(icu, paragraphs[i], fits);
                }
            }
            return string.Join("\n", paragraphs);
        }

        private static bool NeedsBidirectionalLayout(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            foreach (char character in text)
            {
                if ((character >= '\u0590' && character <= '\u08ff') ||
                    (character >= '\ufb1d' && character <= '\ufdff') ||
                    (character >= '\ufe70' && character <= '\ufefc') ||
                    character == '\u200f' || character == '\u202b' ||
                    character == '\u202e' || character == '\u2067')
                {
                    return true;
                }
            }
            return false;
        }

        private static string ReorderParagraph(Icu icu, string text, Func<string, bool> fits)
        {
            var shaped = new char[text.Length];
            int error = 0;
            int length = icu.Shape(text, text.Length, shaped, shaped.Length, ShapeArabicLetters, ref error);
            if (error > 0)
            {
                return text;
            }

            // Arabic shaping also returns spacing presentation forms for vowel marks.
            // Restore those as combining marks so they stay with their base during reordering.
            for (int i = 0; i < length; i++)
            {
                if (shaped[i] >= '\ufe70' && shaped[i] <= '\ufe7f')
                {
                    string decomposed = shaped[i].ToString().Normalize(NormalizationForm.FormKD);
                    shaped[i] = decomposed[decomposed.Length - 1];
                }
            }

            // ICU retains this buffer until the paragraph and its lines are closed.
            GCHandle buffer = GCHandle.Alloc(shaped, GCHandleType.Pinned);
            IntPtr paragraph = icu.Open();
            IntPtr line = IntPtr.Zero;
            try
            {
                if (paragraph == IntPtr.Zero)
                {
                    return text;
                }

                error = 0;
                icu.SetParagraph(paragraph, buffer.AddrOfPinnedObject(), length,
                    DefaultLeftToRight, IntPtr.Zero, ref error);
                if (error > 0)
                {
                    return text;
                }

                var visual = new char[length];
                string whole = WriteVisual(icu, paragraph, visual) ?? text;
                if (fits == null || fits(whole))
                {
                    return whole;
                }

                line = icu.Open();
                if (line == IntPtr.Zero)
                {
                    return whole;
                }

                var wrapped = new StringBuilder();
                int start = 0;
                int previousEnd = 0;
                string previous = null;
                int end = 0;
                while (end < length)
                {
                    // Ordinary spaces are break opportunities. Keep nonbreaking spaces
                    // inside localized names and numbers.
                    while (end < length && shaped[end] != ' ' && shaped[end] != '\t')
                    {
                        end++;
                    }

                    if (end > start)
                    {
                        error = 0;
                        icu.SetLine(paragraph, start, end, line, ref error);
                        string candidate = error > 0 ? null : WriteVisual(icu, line, visual);
                        if (candidate == null)
                        {
                            return whole;
                        }

                        if (previous != null && !fits(candidate))
                        {
                            wrapped.Append(previous).Append('\n');
                            start = previousEnd;
                            while (start < length && (shaped[start] == ' ' || shaped[start] == '\t'))
                            {
                                start++;
                            }
                            end = start;
                            previous = null;
                            continue;
                        }

                        previous = candidate;
                        previousEnd = end;
                    }

                    while (end < length && (shaped[end] == ' ' || shaped[end] == '\t'))
                    {
                        end++;
                    }
                }
                return wrapped.Append(previous).ToString();
            }
            finally
            {
                if (line != IntPtr.Zero)
                {
                    icu.Close(line);
                }
                if (paragraph != IntPtr.Zero)
                {
                    icu.Close(paragraph);
                }
                buffer.Free();
            }
        }

        private static string WriteVisual(Icu icu, IntPtr bidi, char[] output)
        {
            int error = 0;
            int length = icu.WriteReordered(bidi, output, output.Length,
                KeepBaseCombining | MirrorPunctuation | RemoveBidiControls, ref error);
            return error > 0 ? null : new string(output, 0, length);
        }

        private sealed class Icu
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            internal delegate IntPtr OpenBidi();

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            internal delegate void CloseBidi(IntPtr bidi);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            internal delegate void SetBidiParagraph(IntPtr bidi, IntPtr text, int length,
                byte level, IntPtr embeddingLevels, ref int error);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            internal delegate void SetBidiLine(IntPtr paragraph, int start, int limit,
                IntPtr line, ref int error);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
            internal delegate int WriteBidi(IntPtr bidi, [Out] char[] result, int capacity,
                ushort options, ref int error);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
            internal delegate int ShapeLetters([MarshalAs(UnmanagedType.LPWStr)] string source,
                int length, [Out] char[] destination, int capacity, uint options, ref int error);

            internal readonly OpenBidi Open;
            internal readonly CloseBidi Close;
            internal readonly SetBidiParagraph SetParagraph;
            internal readonly SetBidiLine SetLine;
            internal readonly WriteBidi WriteReordered;
            internal readonly ShapeLetters Shape;

            private Icu(Func<string, IntPtr> symbol, string suffix)
            {
                Open = Bind<OpenBidi>(symbol("ubidi_open" + suffix));
                Close = Bind<CloseBidi>(symbol("ubidi_close" + suffix));
                SetParagraph = Bind<SetBidiParagraph>(symbol("ubidi_setPara" + suffix));
                SetLine = Bind<SetBidiLine>(symbol("ubidi_setLine" + suffix));
                WriteReordered = Bind<WriteBidi>(symbol("ubidi_writeReordered" + suffix));
                Shape = Bind<ShapeLetters>(symbol("u_shapeArabic" + suffix));
            }

            internal static Icu Load()
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.OSXEditor:
                        IntPtr mac = OpenMacLibrary("/usr/lib/libicucore.A.dylib", 1);
                        return UseLibrary(mac, name => MacSymbol(mac, name), "", () => CloseMacLibrary(mac));
                    case RuntimePlatform.WindowsEditor:
                        const uint loadFromSystem32 = 0x00000800;
                        IntPtr windows = LoadLibraryEx("icu.dll", IntPtr.Zero, loadFromSystem32);
                        return UseLibrary(windows, name => GetProcAddress(windows, name), "",
                            () => FreeLibrary(windows));
                    case RuntimePlatform.LinuxEditor:
                        return LoadLinux();
                    default:
                        return null;
                }
            }

            private static Icu LoadLinux()
            {
                // Ubuntu's runtime ICU libraries have versioned files and exports.
                for (int version = 99; version >= 60; version--)
                {
                    IntPtr library = OpenLinuxLibrary("libicuuc.so." + version, 1);
                    if (library == IntPtr.Zero)
                    {
                        continue;
                    }

                    Icu result = UseLibrary(library, name => LinuxSymbol(library, name),
                        "_" + version, () => CloseLinuxLibrary(library));
                    if (result != null)
                    {
                        return result;
                    }
                }
                return null;
            }

            private static Icu UseLibrary(IntPtr library, Func<string, IntPtr> symbol,
                string suffix, Action release)
            {
                if (library == IntPtr.Zero)
                {
                    return null;
                }

                Icu result = TryBind(symbol, suffix);
                if (result == null)
                {
                    release();
                    return null;
                }

                AssemblyReloadEvents.beforeAssemblyReload += () => release();
                return result;
            }

            private static Icu TryBind(Func<string, IntPtr> symbol, string suffix)
            {
                var icu = new Icu(symbol, suffix);
                return icu.Open != null && icu.Close != null && icu.SetParagraph != null &&
                    icu.SetLine != null && icu.WriteReordered != null && icu.Shape != null ? icu : null;
            }

            private static T Bind<T>(IntPtr address) where T : Delegate =>
                address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(address);

            [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlopen")]
            private static extern IntPtr OpenMacLibrary(string name, int mode);

            [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlclose")]
            private static extern int CloseMacLibrary(IntPtr library);

            [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlsym")]
            private static extern IntPtr MacSymbol(IntPtr library, string name);

            [DllImport("libdl.so.2", EntryPoint = "dlopen")]
            private static extern IntPtr OpenLinuxLibrary(string name, int mode);

            [DllImport("libdl.so.2", EntryPoint = "dlclose")]
            private static extern int CloseLinuxLibrary(IntPtr library);

            [DllImport("libdl.so.2", EntryPoint = "dlsym")]
            private static extern IntPtr LinuxSymbol(IntPtr library, string name);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true,
                EntryPoint = "LoadLibraryExW")]
            private static extern IntPtr LoadLibraryEx(string name, IntPtr file, uint flags);

            [DllImport("kernel32.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool FreeLibrary(IntPtr library);

            [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
            private static extern IntPtr GetProcAddress(IntPtr library, string name);
        }
    }
}
