using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace NativePrompt.Editor
{
    internal static class EditorPreviewMarkedArabic
    {
        internal static void Attach(TextElement element, string text)
        {
            if (Application.platform != RuntimePlatform.OSXEditor || !ContainsArabicMarks(text))
            {
                return;
            }

            _ = new MacTextDrawing(element, text);
        }

        internal static bool ContainsArabicMarks(string text)
        {
            foreach (char character in text)
            {
                if (((character >= '\u0610' && character <= '\u061a') ||
                     (character >= '\u064b' && character <= '\u065f') ||
                     character == '\u0670' ||
                     (character >= '\u06d6' && character <= '\u06ed') ||
                     (character >= '\u0880' && character <= '\u08ff')) &&
                    CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                {
                    return true;
                }
            }
            return false;
        }

        private sealed class MacTextDrawing
        {
            private const float RasterScale = 3;
            private readonly TextElement _element;
            private readonly string _text;
            private readonly Action<MeshGenerationContext> _standardDraw;
            private readonly StyleLength _originalMinHeight;
            private Texture2D _texture;
            private float _width;
            private float _fontSize;
            private TextAnchor _alignment;
            private FontStyle _fontStyle;
            private float _minimumLabelHeight;
            private bool _setsMinHeight;

            internal MacTextDrawing(TextElement element, string text)
            {
                _element = element;
                _text = text;
                _standardDraw = element.generateVisualContent;
                _originalMinHeight = element.style.minHeight;
                element.generateVisualContent = Draw;
                element.RegisterCallback<GeometryChangedEvent>(_ => UpdateTexture());
                element.RegisterCallback<AttachToPanelEvent>(_ => element.schedule.Execute(UpdateTexture));
                element.RegisterCallback<DetachFromPanelEvent>(_ => ReleaseTexture());
            }

            private void UpdateTexture()
            {
                float width = _element.contentRect.width;
                IResolvedStyle style = _element.resolvedStyle;
                if (!(width > 0 && style.fontSize > 0) ||
                    (_texture != null && Mathf.Approximately(width, _width) &&
                     Mathf.Approximately(style.fontSize, _fontSize) &&
                     style.unityFontStyleAndWeight == _fontStyle && style.unityTextAlign == _alignment))
                {
                    return;
                }

                ReleaseTexture();
                _width = width;
                _fontSize = style.fontSize;
                _fontStyle = style.unityFontStyleAndWeight;
                _alignment = style.unityTextAlign;
                bool bold = _fontStyle == FontStyle.Bold || _fontStyle == FontStyle.BoldAndItalic;
                double lineWidth = style.whiteSpace == WhiteSpace.Normal ? width * RasterScale : double.MaxValue;
                _texture = CoreText.Rasterize(_text, _fontSize * RasterScale, bold,
                    lineWidth, HorizontalAlignment(_alignment));
                if (_texture != null && _element is Label)
                {
                    float requiredHeight = _texture.height / RasterScale +
                        style.paddingTop + style.paddingBottom + style.borderTopWidth + style.borderBottomWidth;
                    if (!_setsMinHeight)
                    {
                        _minimumLabelHeight = style.minHeight.value;
                    }
                    if (_setsMinHeight || requiredHeight > _element.layout.height)
                    {
                        _setsMinHeight = requiredHeight > _minimumLabelHeight;
                        _element.style.minHeight = _setsMinHeight
                            ? new StyleLength(requiredHeight)
                            : _originalMinHeight;
                    }
                }
                _element.MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                if (_texture == null)
                {
                    _standardDraw?.Invoke(context);
                    return;
                }

                Rect box = _element.contentRect;
                float width = _texture.width / RasterScale;
                float height = _texture.height / RasterScale;
                float left = box.x + (box.width - width) * HorizontalAlignment(_alignment);
                float top = box.y + (box.height - height) * ((int)_alignment / 3) * 0.5f;
                Color32 color = _element.resolvedStyle.color;
                MeshWriteData mesh = context.Allocate(4, 6, _texture);
                mesh.SetNextVertex(VertexAt(left, top, 0, 1, color));
                mesh.SetNextVertex(VertexAt(left + width, top, 1, 1, color));
                mesh.SetNextVertex(VertexAt(left + width, top + height, 1, 0, color));
                mesh.SetNextVertex(VertexAt(left, top + height, 0, 0, color));
                mesh.SetNextIndex(0);
                mesh.SetNextIndex(1);
                mesh.SetNextIndex(2);
                mesh.SetNextIndex(2);
                mesh.SetNextIndex(3);
                mesh.SetNextIndex(0);
            }

            private static float HorizontalAlignment(TextAnchor alignment) => ((int)alignment % 3) * 0.5f;

            private static Vertex VertexAt(float x, float y, float u, float v, Color32 color) =>
                new Vertex { position = new Vector3(x, y, Vertex.nearZ), uv = new Vector2(u, v), tint = color };

            private void ReleaseTexture()
            {
                if (_texture == null)
                {
                    return;
                }
                if (Application.isPlaying)
                {
                    Object.Destroy(_texture);
                }
                else
                {
                    Object.DestroyImmediate(_texture);
                }
                _texture = null;
            }
        }

        private static class CoreText
        {
            private const string Cf = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
            private const string Ct = "/System/Library/Frameworks/CoreText.framework/CoreText";
            private const string Cg = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
            private const uint AlphaOnlyBitmap = 7;
            private const uint SystemFont = 2;
            private const uint EmphasizedSystemFont = 3;

            [StructLayout(LayoutKind.Sequential)]
            private readonly struct Range
            {
                public readonly long Location;
                public readonly long Length;

                public Range(long location, long length)
                {
                    Location = location;
                    Length = length;
                }
            }

            private struct Line
            {
                public IntPtr Handle;
                public double Width;
                public double Ascent;
                public double Descent;
                public double Leading;
            }

            internal static Texture2D Rasterize(string text, double fontSize, bool bold,
                double maxWidth, float horizontalAlignment)
            {
                text = text.Replace("\r\n", "\n").Replace('\r', '\n');
                IntPtr nativeText = CFStringCreateWithCharacters(IntPtr.Zero, text, text.Length);
                IntPtr attributed = CFAttributedStringCreateMutable(IntPtr.Zero, 0);
                IntPtr font = CTFontCreateUIFontForLanguage(bold ? EmphasizedSystemFont : SystemFont,
                    fontSize, IntPtr.Zero);
                IntPtr fontKey = CFStringCreateWithCharacters(IntPtr.Zero, "NSFont", 6);
                IntPtr typesetter = IntPtr.Zero;
                var lines = new List<Line>();
                try
                {
                    if (nativeText == IntPtr.Zero || attributed == IntPtr.Zero ||
                        font == IntPtr.Zero || fontKey == IntPtr.Zero)
                    {
                        return null;
                    }

                    CFAttributedStringReplaceString(attributed, new Range(0, 0), nativeText);
                    CFAttributedStringSetAttribute(attributed, new Range(0, text.Length), fontKey, font);
                    typesetter = CTTypesetterCreateWithAttributedString(attributed);
                    if (typesetter == IntPtr.Zero)
                    {
                        return null;
                    }

                    double width = 0;
                    double height = 0;
                    for (long start = 0; start < text.Length;)
                    {
                        long length = CTTypesetterSuggestLineBreak(typesetter, start, maxWidth);
                        if (length == 0)
                        {
                            length = CTTypesetterSuggestClusterBreak(typesetter, start, maxWidth);
                        }
                        if (length == 0)
                        {
                            return null;
                        }

                        var line = new Line { Handle = CTTypesetterCreateLine(typesetter, new Range(start, length)) };
                        if (line.Handle == IntPtr.Zero)
                        {
                            return null;
                        }

                        line.Width = CTLineGetTypographicBounds(line.Handle,
                            out line.Ascent, out line.Descent, out line.Leading);
                        lines.Add(line);
                        width = Math.Max(width, line.Width);
                        height += line.Ascent + line.Descent + line.Leading;
                        start += length;
                    }

                    return DrawLines(lines, width, height, fontSize, horizontalAlignment);
                }
                finally
                {
                    foreach (Line line in lines)
                    {
                        Release(line.Handle);
                    }
                    Release(typesetter);
                    Release(fontKey);
                    Release(font);
                    Release(attributed);
                    Release(nativeText);
                }
            }

            private static Texture2D DrawLines(List<Line> lines, double width, double height,
                double fontSize, float horizontalAlignment)
            {
                // Font ink (such as a vowel mark) can slightly exceed the typographic bounds.
                int padding = (int)Math.Ceiling(fontSize * 0.12);
                int pixelWidth = (int)Math.Ceiling(width) + padding * 2;
                int pixelHeight = (int)Math.Ceiling(height) + padding * 2;
                int maxSize = SystemInfo.maxTextureSize;
                if (pixelWidth <= 0 || pixelHeight <= 0 || pixelWidth > maxSize || pixelHeight > maxSize)
                {
                    return null;
                }

                IntPtr bitmap = CGBitmapContextCreate(IntPtr.Zero, (UIntPtr)pixelWidth,
                    (UIntPtr)pixelHeight, (UIntPtr)8, UIntPtr.Zero, IntPtr.Zero, AlphaOnlyBitmap);
                if (bitmap == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    double top = pixelHeight - padding;
                    foreach (Line line in lines)
                    {
                        CGContextSetTextPosition(bitmap, padding + (width - line.Width) * horizontalAlignment,
                            top - line.Ascent);
                        CTLineDraw(line.Handle, bitmap);
                        top -= line.Ascent + line.Descent + line.Leading;
                    }

                    var pixels = new Color32[pixelWidth * pixelHeight];
                    var coverage = new byte[pixelWidth];
                    IntPtr bitmapData = CGBitmapContextGetData(bitmap);
                    long stride = (long)CGBitmapContextGetBytesPerRow(bitmap);
                    for (int y = 0; y < pixelHeight; y++)
                    {
                        IntPtr row = new IntPtr(bitmapData.ToInt64() + stride * y);
                        Marshal.Copy(row, coverage, 0, pixelWidth);
                        int offset = (pixelHeight - y - 1) * pixelWidth;
                        for (int x = 0; x < pixelWidth; x++)
                        {
                            pixels[offset + x] = new Color32(255, 255, 255, coverage[x]);
                        }
                    }

                    // White RGB lets the mesh tint preserve the element's USS text color.
                    var texture = new Texture2D(pixelWidth, pixelHeight, TextureFormat.RGBA32, false, true)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    texture.SetPixels32(pixels);
                    texture.Apply(false, true);
                    return texture;
                }
                finally
                {
                    CGContextRelease(bitmap);
                }
            }

            private static void Release(IntPtr handle)
            {
                if (handle != IntPtr.Zero)
                {
                    CFRelease(handle);
                }
            }

            [DllImport(Cf, CharSet = CharSet.Unicode)]
            private static extern IntPtr CFStringCreateWithCharacters(IntPtr allocator,
                [MarshalAs(UnmanagedType.LPWStr)] string text, long length);
            [DllImport(Cf)]
            private static extern IntPtr CFAttributedStringCreateMutable(IntPtr allocator, long maxLength);
            [DllImport(Cf)]
            private static extern void CFAttributedStringReplaceString(IntPtr text, Range range, IntPtr replacement);
            [DllImport(Cf)]
            private static extern void CFAttributedStringSetAttribute(IntPtr text, Range range, IntPtr name, IntPtr value);
            [DllImport(Cf)]
            private static extern void CFRelease(IntPtr handle);

            [DllImport(Ct)]
            private static extern IntPtr CTFontCreateUIFontForLanguage(uint type, double size, IntPtr language);
            [DllImport(Ct)]
            private static extern IntPtr CTTypesetterCreateWithAttributedString(IntPtr text);
            [DllImport(Ct)]
            private static extern long CTTypesetterSuggestLineBreak(IntPtr typesetter, long start, double width);
            [DllImport(Ct)]
            private static extern long CTTypesetterSuggestClusterBreak(IntPtr typesetter, long start, double width);
            [DllImport(Ct)]
            private static extern IntPtr CTTypesetterCreateLine(IntPtr typesetter, Range range);
            [DllImport(Ct)]
            private static extern double CTLineGetTypographicBounds(IntPtr line,
                out double ascent, out double descent, out double leading);
            [DllImport(Ct)]
            private static extern void CTLineDraw(IntPtr line, IntPtr context);

            [DllImport(Cg)]
            private static extern IntPtr CGBitmapContextCreate(IntPtr data, UIntPtr width, UIntPtr height,
                UIntPtr bitsPerComponent, UIntPtr bytesPerRow, IntPtr colorSpace, uint bitmapInfo);
            [DllImport(Cg)]
            private static extern IntPtr CGBitmapContextGetData(IntPtr context);
            [DllImport(Cg)]
            private static extern UIntPtr CGBitmapContextGetBytesPerRow(IntPtr context);
            [DllImport(Cg)]
            private static extern void CGContextSetTextPosition(IntPtr context, double x, double y);
            [DllImport(Cg)]
            private static extern void CGContextRelease(IntPtr context);
        }
    }
}
