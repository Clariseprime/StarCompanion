using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using WpfTextBlock = System.Windows.Controls.TextBlock;

namespace StarCitizenFleetManager.Resources;

/// <summary>
/// WPF still owns shaping, layout, inlines, trimming and accessibility. Only the
/// final glyph rasterization is independent; parent animations are unchanged.
/// </summary>
[System.Windows.Markup.ContentProperty(nameof(Inlines))]
public sealed class CrispTextBlock : System.Windows.Controls.Control
{
    private readonly WpfTextBlock _layout = new() { Opacity = 0, IsHitTestVisible = false };
    private readonly HashSet<Brush> _inkSubscriptions = [];
    private BitmapSource? _cachedBitmap;
    private Rect _cachedBounds;
    private int _cachedInkFingerprint;
    private bool _rasterValid, _cachedFallback;
    internal bool DeferUnpreparedRasterization { get; set; }
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(CrispTextBlock), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d,e)=>((CrispTextBlock)d)._layout.Text=(string?)e.NewValue??string.Empty));
    public static readonly DependencyProperty TextWrappingProperty = DependencyProperty.Register(nameof(TextWrapping), typeof(TextWrapping), typeof(CrispTextBlock), new FrameworkPropertyMetadata(TextWrapping.NoWrap, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d,e)=>((CrispTextBlock)d)._layout.TextWrapping=(TextWrapping)e.NewValue));
    public static readonly DependencyProperty TextTrimmingProperty = DependencyProperty.Register(nameof(TextTrimming), typeof(TextTrimming), typeof(CrispTextBlock), new FrameworkPropertyMetadata(TextTrimming.None, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d,e)=>((CrispTextBlock)d)._layout.TextTrimming=(TextTrimming)e.NewValue));
    public static readonly DependencyProperty TextAlignmentProperty = DependencyProperty.Register(nameof(TextAlignment), typeof(TextAlignment), typeof(CrispTextBlock), new FrameworkPropertyMetadata(TextAlignment.Left, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d,e)=>((CrispTextBlock)d)._layout.TextAlignment=(TextAlignment)e.NewValue));
    public static readonly DependencyProperty LineHeightProperty = DependencyProperty.Register(nameof(LineHeight), typeof(double), typeof(CrispTextBlock), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d,e)=>((CrispTextBlock)d)._layout.LineHeight=(double)e.NewValue));
    public static readonly DependencyProperty LineStackingStrategyProperty = DependencyProperty.Register(nameof(LineStackingStrategy), typeof(System.Windows.LineStackingStrategy), typeof(CrispTextBlock), new FrameworkPropertyMetadata(System.Windows.LineStackingStrategy.MaxHeight, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d,e)=>((CrispTextBlock)d)._layout.LineStackingStrategy=(System.Windows.LineStackingStrategy)e.NewValue));
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public string Text { get=>_layout.Text; set=>SetValue(TextProperty,value); }
    public TextWrapping TextWrapping { get=>(TextWrapping)GetValue(TextWrappingProperty);set=>SetValue(TextWrappingProperty,value); }
    public TextTrimming TextTrimming { get=>(TextTrimming)GetValue(TextTrimmingProperty);set=>SetValue(TextTrimmingProperty,value); }
    public TextAlignment TextAlignment { get=>(TextAlignment)GetValue(TextAlignmentProperty);set=>SetValue(TextAlignmentProperty,value); }
    public double LineHeight { get=>(double)GetValue(LineHeightProperty);set=>SetValue(LineHeightProperty,value); }
    public System.Windows.LineStackingStrategy LineStackingStrategy { get=>(System.Windows.LineStackingStrategy)GetValue(LineStackingStrategyProperty);set=>SetValue(LineStackingStrategyProperty,value); }
    public System.Windows.Documents.InlineCollection Inlines => _layout.Inlines;
    public CrispTextBlock()
    {
        Focusable=false;IsTabStop=false;UseLayoutRounding=true;SnapsToDevicePixels=true;
        AddVisualChild(_layout);AddLogicalChild(_layout);
        foreach(var name in new[]{nameof(FontFamily),nameof(FontSize),nameof(FontWeight),nameof(FontStyle),nameof(FontStretch),nameof(Foreground)})
            System.Windows.Data.BindingOperations.SetBinding(_layout, name switch
            {
                nameof(FontFamily)=>WpfTextBlock.FontFamilyProperty, nameof(FontSize)=>WpfTextBlock.FontSizeProperty,
                nameof(FontWeight)=>WpfTextBlock.FontWeightProperty, nameof(FontStyle)=>WpfTextBlock.FontStyleProperty,
                nameof(FontStretch)=>WpfTextBlock.FontStretchProperty, _=>WpfTextBlock.ForegroundProperty
            },new System.Windows.Data.Binding(name){Source=this});
        Loaded+=(_,_)=>
        {
            RefreshInkSubscriptions();
            if (_rasterValid && _cachedInkFingerprint != CurrentInkFingerprint()) _rasterValid=false;
            if (!_rasterValid) InvalidateVisual();
        };
        Unloaded+=(_,_)=>{foreach(var ink in _inkSubscriptions)if(!ink.IsFrozen)ink.Changed-=OnInkChanged;_inkSubscriptions.Clear();};
        TextOptions.SetTextFormattingMode(this, InterfaceTypography.InterfaceFormattingMode);
        TextOptions.SetTextRenderingMode(this, InterfaceTypography.InterfaceRenderingMode);
    }
    protected override int VisualChildrenCount=>1;
    protected override Visual GetVisualChild(int index)=>index==0?_layout:throw new ArgumentOutOfRangeException(nameof(index));
    protected override System.Collections.IEnumerator LogicalChildren=>new object[]{_layout}.GetEnumerator();
    protected override Size MeasureOverride(Size availableSize) { _rasterValid=false;_layout.Measure(availableSize);InvalidateVisual();return _layout.DesiredSize; }
    protected override Size ArrangeOverride(Size finalSize) { if(finalSize!=RenderSize)_rasterValid=false;_layout.Arrange(new Rect(finalSize));return finalSize; }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(Background is not null)dc.DrawRectangle(Background,null,new Rect(RenderSize));
        if (!InterfaceTypography.UseIndependentTextRasterizer || InterfaceTypography.ActiveChineseProfile==InterfaceTypography.ChineseFontProfile.System)
        { _layout.Opacity=1;_layout.IsHitTestVisible=true;return; }
        if (DeferUnpreparedRasterization && !_rasterValid)
        { _layout.Opacity=0;_layout.IsHitTestVisible=false;return; }
        PrepareRaster();
        _layout.Opacity=_cachedFallback?1:0;_layout.IsHitTestVisible=_cachedFallback;
        if(_cachedBitmap is not null)dc.DrawImage(_cachedBitmap,_cachedBounds);
    }
    // Resource preparation for an already arranged, real page before its fade.
    // No synthetic page or full-window bitmap is created.
    internal bool PrepareRaster()
    {
        if(_rasterValid || RenderSize.Width<=0 || RenderSize.Height<=0 || !InterfaceTypography.UseIndependentTextRasterizer || InterfaceTypography.ActiveChineseProfile==InterfaceTypography.ChineseFontProfile.System)return false;
        RefreshInkSubscriptions();
        _cachedInkFingerprint=CurrentInkFingerprint();
        var sharedKey=SharedRasterCacheKey(_cachedInkFingerprint);
        if(sharedKey is not null && GlyphRasterizer.TryGetCachedBitmap(sharedKey,out var cachedBitmap,out var cachedBounds))
        {
            _cachedBitmap=cachedBitmap;_cachedBounds=cachedBounds;_cachedFallback=false;_rasterValid=true;return true;
        }
        var drawing=TextGlyphLayout.Create(_layout,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        _cachedBitmap=null;_cachedFallback=false;_rasterValid=true;
        if(drawing is not null && drawing.Bounds.IsEmpty)return true;
        if(drawing is null || !GlyphRasterizer.TryRasterize(drawing,VisualTreeHelper.GetDpi(this),out var bitmap,out var bounds))
        { _cachedFallback=true;return true; }
        _cachedBitmap=bitmap;_cachedBounds=bounds;
        if(sharedKey is not null && bitmap is not null && (long)bitmap.PixelWidth*bitmap.PixelHeight<=32768)
            GlyphRasterizer.StoreCachedBitmap(sharedKey,bitmap,bounds);
        return true;
    }
    private string? SharedRasterCacheKey(int inkFingerprint)
    {
        if(_layout.Inlines.Count>0 || Text.Length>128)return null;
        var dpi=VisualTreeHelper.GetDpi(this);
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        return string.Join('\u001f',Text,FontFamily.Source,FontSize.ToString("R",culture),FontWeight.ToOpenTypeWeight(),
            FontStyle,FontStretch,inkFingerprint,RenderSize.Width.ToString("R",culture),RenderSize.Height.ToString("R",culture),
            dpi.DpiScaleX.ToString("R",culture),dpi.DpiScaleY.ToString("R",culture),TextWrapping,TextTrimming,TextAlignment,
            LineHeight.ToString("R",culture),LineStackingStrategy,FlowDirection,Language.IetfLanguageTag,
            Padding.Left.ToString("R",culture),Padding.Top.ToString("R",culture),Padding.Right.ToString("R",culture),Padding.Bottom.ToString("R",culture));
    }
    private int CurrentInkFingerprint()
    {
        var hash=new HashCode();
        void Add(Brush brush)
        {
            hash.Add(brush.GetType());hash.Add(brush.Opacity);
            switch(brush)
            {
                case SolidColorBrush solid: hash.Add(solid.Color);break;
                case GradientBrush gradient:
                    foreach(var stop in gradient.GradientStops){hash.Add(stop.Color);hash.Add(stop.Offset);}
                    break;
                case ImageBrush image: hash.Add(image.ImageSource);break;
            }
        }
        void AddInline(System.Windows.Documents.Inline inline)
        {
            Add(inline.Foreground);
            if(inline is System.Windows.Documents.Span span)foreach(var child in span.Inlines)AddInline(child);
        }
        Add(_layout.Foreground);
        foreach(var inline in _layout.Inlines)AddInline(inline);
        return hash.ToHashCode();
    }
    private void OnInkChanged(object? sender,EventArgs e){_rasterValid=false;InvalidateVisual();}
    private void RefreshInkSubscriptions()
    {
        if(!IsLoaded)return;
        var inks=new HashSet<Brush>{_layout.Foreground};
        void Add(System.Windows.Documents.Inline item)
        {
            inks.Add(item.Foreground);
            if(item is System.Windows.Documents.Span span)foreach(var child in span.Inlines)Add(child);
        }
        foreach(var item in _layout.Inlines)Add(item);
        inks.RemoveWhere(ink=>ink.IsFrozen);
        foreach(var old in _inkSubscriptions.Except(inks).ToArray()){if(!old.IsFrozen)old.Changed-=OnInkChanged;_inkSubscriptions.Remove(old);}
        foreach(var ink in inks.Except(_inkSubscriptions)){ink.Changed+=OnInkChanged;_inkSubscriptions.Add(ink);}
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi) { base.OnDpiChanged(oldDpi,newDpi);_rasterValid=false;InvalidateVisual(); }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.Property==ForegroundProperty || e.Property==FontSizeProperty || e.Property==FontFamilyProperty ||
           e.Property==FontWeightProperty || e.Property==FontStyleProperty || e.Property==FontStretchProperty ||
           e.Property==TextProperty || e.Property==TextWrappingProperty || e.Property==TextTrimmingProperty ||
           e.Property==TextAlignmentProperty || e.Property==LineHeightProperty || e.Property==LineStackingStrategyProperty ||
           e.Property==PaddingProperty || e.Property==FlowDirectionProperty || e.Property==LanguageProperty)_rasterValid=false;
        if(_layout is not null && e.Property==PaddingProperty)_layout.Padding=(Thickness)e.NewValue;
        if(e.Property==ForegroundProperty || e.Property==FontSizeProperty || e.Property==FontFamilyProperty || e.Property==FontWeightProperty || e.Property==FontStyleProperty)InvalidateVisual();
    }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()=>new LabelPeer(this);
    private sealed class LabelPeer(CrispTextBlock owner):System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore()=>System.Windows.Automation.Peers.AutomationControlType.Text;
        protected override string GetClassNameCore()=>nameof(CrispTextBlock);
        protected override string GetNameCore()=>((CrispTextBlock)Owner).Text;
    }
}

internal static class TextGlyphLayout
{
    internal static DrawingGroup? Create(WpfTextBlock block,double dpi)
    {
        var runs=new List<(string Text,RunProperties Props)>();
        bool Add(System.Windows.Documents.Inline inline)
        {
            if(inline is System.Windows.Documents.Run run) { if(run.BaselineAlignment!=BaselineAlignment.Baseline)return false; runs.Add((run.Text,new RunProperties(run)));return true;}
            if(inline is System.Windows.Documents.LineBreak) {runs.Add(("\n",new RunProperties(block)));return true;}
            if(inline is System.Windows.Documents.Hyperlink || inline is System.Windows.Documents.InlineUIContainer)return false;
            if(inline is System.Windows.Documents.Span span)return span.Inlines.Cast<System.Windows.Documents.Inline>().All(Add);
            return false;
        }
        if(!block.Inlines.Cast<System.Windows.Documents.Inline>().All(Add))return null;
        var source=new Source(runs){PixelsPerDip=dpi};
        if(source.Length==0)return new DrawingGroup();
        using var formatter=System.Windows.Media.TextFormatting.TextFormatter.Create(InterfaceTypography.InterfaceFormattingMode);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            int offset=0;double y=block.Padding.Top;
            // Layout rounding can remove a fractional physical pixel from WPF measured text.
            // Keep that rounding tolerance when formatting the same runs again.
            var width=Math.Max(1,block.RenderSize.Width-block.Padding.Left-block.Padding.Right + 1 / dpi);
            var paragraph=new Paragraph(block,new RunProperties(block));
            System.Windows.Media.TextFormatting.TextLineBreak? previous=null;
            try
            {
                while(offset<source.Length && y<block.RenderSize.Height+1)
                {
                    using var line=formatter.FormatLine(source,offset,width,paragraph,previous);
                    previous?.Dispose();previous=line.GetTextLineBreak();
                    System.Windows.Media.TextFormatting.TextLine? collapsed=null;
                    if(line.HasOverflowed && block.TextTrimming!=TextTrimming.None)
                        collapsed=line.Collapse(block.TextTrimming==TextTrimming.WordEllipsis
                          ? new System.Windows.Media.TextFormatting.TextTrailingWordEllipsis(width,paragraph.DefaultTextRunProperties)
                          : new System.Windows.Media.TextFormatting.TextTrailingCharacterEllipsis(width,paragraph.DefaultTextRunProperties));
                    using(collapsed)(collapsed??line).Draw(dc,new Point(block.Padding.Left,y),System.Windows.Media.TextFormatting.InvertAxes.None);
                    if(line.Length<=0)break;
                    offset+=line.Length;y+=line.Height;
                    if(block.TextWrapping==TextWrapping.NoWrap && line.NewlineLength==0)break;
                }
            }
            finally{previous?.Dispose();}
        }
        return visual.Drawing;
    }
    private sealed class RunProperties:System.Windows.Media.TextFormatting.TextRunProperties
    {
        private readonly Typeface face;private readonly double size;private readonly Brush ink;private readonly System.Windows.TextDecorationCollection? decorations;
        internal RunProperties(System.Windows.Documents.TextElement e){face=new(e.FontFamily,e.FontStyle,e.FontWeight,e.FontStretch);size=e.FontSize;ink=e.Foreground;decorations=e is System.Windows.Documents.Inline i?i.TextDecorations:null;}
        internal RunProperties(WpfTextBlock e){face=new(e.FontFamily,e.FontStyle,e.FontWeight,e.FontStretch);size=e.FontSize;ink=e.Foreground;decorations=e.TextDecorations;}
        public override Typeface Typeface=>face;public override double FontRenderingEmSize=>size;public override double FontHintingEmSize=>size;
        public override System.Windows.TextDecorationCollection? TextDecorations=>decorations;public override Brush ForegroundBrush=>ink;public override Brush? BackgroundBrush=>null;
        public override System.Globalization.CultureInfo CultureInfo=>System.Globalization.CultureInfo.GetCultureInfo("zh-CN");public override TextEffectCollection? TextEffects=>null;
    }
    private sealed class Source:System.Windows.Media.TextFormatting.TextSource
    {
        private readonly List<(string Text,RunProperties Props)> runs;internal int Length{get;}
        internal Source(List<(string Text,RunProperties Props)> r){runs=r;Length=r.Sum(x=>x.Text.Length);}
        public override System.Windows.Media.TextFormatting.TextRun GetTextRun(int i)
        {
            foreach(var r in runs){if(i<r.Text.Length)return new System.Windows.Media.TextFormatting.TextCharacters(r.Text,i,r.Text.Length-i,r.Props);i-=r.Text.Length;}
            return new System.Windows.Media.TextFormatting.TextEndOfParagraph(1);
        }
        public override System.Windows.Media.TextFormatting.TextSpan<System.Windows.Media.TextFormatting.CultureSpecificCharacterBufferRange> GetPrecedingText(int i)=>new(0,new System.Windows.Media.TextFormatting.CultureSpecificCharacterBufferRange(System.Globalization.CultureInfo.InvariantCulture,new System.Windows.Media.TextFormatting.CharacterBufferRange(string.Empty,0,0)));
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int i)=>i;
    }
    private sealed class Paragraph(WpfTextBlock block,RunProperties properties):System.Windows.Media.TextFormatting.TextParagraphProperties
    {
        public override FlowDirection FlowDirection=>block.FlowDirection;public override TextAlignment TextAlignment=>block.TextAlignment;
        public override double LineHeight=>double.IsNaN(block.LineHeight)?0:block.LineHeight;public override bool FirstLineInParagraph=>true;
        public override System.Windows.Media.TextFormatting.TextRunProperties DefaultTextRunProperties=>properties;public override TextWrapping TextWrapping=>block.TextWrapping;
        public override System.Windows.Media.TextFormatting.TextMarkerProperties? TextMarkerProperties=>null;public override double Indent=>0;
    }
}
internal static class GlyphRasterizer
{
    private static readonly Dictionary<string, SKTypeface> Faces = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object FaceLock = new();
    private static bool _reportedFailure;
    private static readonly object BitmapCacheLock = new();
    private static readonly Dictionary<string,(BitmapSource Bitmap,Rect Bounds,long Pixels)> BitmapCache = new(StringComparer.Ordinal);
    private static readonly Queue<string> BitmapCacheOrder = new();
    private static long BitmapCachePixels;
    internal static long RasterizedCount { get; private set; }
    internal static long FallbackCount { get; private set; }

    internal static bool TryGetCachedBitmap(string key,out BitmapSource? bitmap,out Rect bounds)
    {
        lock(BitmapCacheLock)
        {
            if(BitmapCache.TryGetValue(key,out var item)){bitmap=item.Bitmap;bounds=item.Bounds;return true;}
        }
        bitmap=null;bounds=Rect.Empty;return false;
    }
    internal static void StoreCachedBitmap(string key,BitmapSource bitmap,Rect bounds)
    {
        lock(BitmapCacheLock)
        {
            if(BitmapCache.ContainsKey(key))return;
            var pixels=(long)bitmap.PixelWidth*bitmap.PixelHeight;
            BitmapCache.Add(key,(bitmap,bounds,pixels));BitmapCachePixels+=pixels;BitmapCacheOrder.Enqueue(key);
            while((BitmapCache.Count>384 || BitmapCachePixels>4_000_000) && BitmapCacheOrder.TryDequeue(out var oldest))
                if(BitmapCache.Remove(oldest,out var removed))BitmapCachePixels-=removed.Pixels;
        }
    }

    internal static bool TryRasterize(Drawing drawing, DpiScale dpi, out BitmapSource? bitmap, out Rect target)
    {
        bitmap = null; target = Rect.Empty;
        try
        {
            // Validate the complete drawing before writing any pixels. Complex
            // unsupported effects, RTL/vertical glyphs or fonts retain WPF rendering.
            if (!Supports(drawing, 0)) { FallbackCount++; return false; }
            var ink = drawing.Bounds;
            var x = Math.Floor(ink.Left * dpi.DpiScaleX) - 1;
            var y = Math.Floor(ink.Top * dpi.DpiScaleY) - 1;
            var width = checked((int)(Math.Ceiling(ink.Right * dpi.DpiScaleX) + 1 - x));
            var height = checked((int)(Math.Ceiling(ink.Bottom * dpi.DpiScaleY) + 1 - y));
            if (width <= 0 || height <= 0 || width > 8192 || height > 4096 || (long)width * height > 4_000_000)
            { FallbackCount++; return false; }
            using var pixels = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(pixels))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Translate((float)-x, (float)-y);
                canvas.Scale((float)dpi.DpiScaleX, (float)dpi.DpiScaleY);
                PaintDrawing(canvas, drawing, 1);
                canvas.Flush();
            }
            bitmap = BitmapSource.Create(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY,
                PixelFormats.Pbgra32, null, pixels.GetPixels(), pixels.ByteCount, pixels.RowBytes);
            bitmap.Freeze();
            target = new Rect(x / dpi.DpiScaleX, y / dpi.DpiScaleY, width / dpi.DpiScaleX, height / dpi.DpiScaleY);
            RasterizedCount++;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
            TypeInitializationException or ArgumentException or InvalidOperationException or OverflowException or System.IO.IOException)
        {
            FallbackCount++;
            if (!_reportedFailure)
            {
                _reportedFailure = true;
                System.Diagnostics.Trace.TraceWarning("Independent text rasterizer fallback: {0}", ex.Message);
            }
            return false;
        }
    }

    private static bool Supports(Drawing drawing, int depth)
    {
        if (depth > 32) return false;
        if (drawing is GlyphRunDrawing glyph)
            return glyph.ForegroundBrush is SolidColorBrush && !glyph.GlyphRun.IsSideways &&
                (glyph.GlyphRun.BidiLevel & 1) == 0 && GetFace(glyph.GlyphRun.GlyphTypeface) is not null;
        if (drawing is DrawingGroup group)
            return group.OpacityMask is null && (group.ClipGeometry is null || group.ClipGeometry is RectangleGeometry) &&
                group.Children.All(child => Supports(child, depth + 1));
        return false;
    }

    private static SKTypeface? GetFace(GlyphTypeface glyph)
    {
        if (!glyph.FontUri.IsFile) return null;
        var file = glyph.FontUri.LocalPath;
        // Collection face indices are not exposed by WPF GlyphTypeface. Do not
        // risk drawing the wrong face/glyph index from a TTC or variable resource.
        if (!System.IO.Path.GetExtension(file).Equals(".ttf", StringComparison.OrdinalIgnoreCase) &&
            !System.IO.Path.GetExtension(file).Equals(".otf", StringComparison.OrdinalIgnoreCase)) return null;
        lock (FaceLock)
        {
            if (Faces.TryGetValue(file, out var cached)) return cached;
            var face = SKTypeface.FromFile(file);
            if (face is null) return null;
            Faces[file] = face;
            return face;
        }
    }

    private static void PaintDrawing(SKCanvas canvas, Drawing drawing, double alpha)
    {
        if (drawing is DrawingGroup group)
        {
            canvas.Save();
            var m = group.Transform?.Value ?? Matrix.Identity;
            var matrix = new SKMatrix
            {
                ScaleX = (float)m.M11, SkewX = (float)m.M21, TransX = (float)m.OffsetX,
                SkewY = (float)m.M12, ScaleY = (float)m.M22, TransY = (float)m.OffsetY, Persp2 = 1
            };
            canvas.Concat(in matrix);
            if (group.ClipGeometry is RectangleGeometry clip)
                canvas.ClipRect(new SKRect((float)clip.Rect.Left, (float)clip.Rect.Top, (float)clip.Rect.Right, (float)clip.Rect.Bottom));
            foreach (var child in group.Children) PaintDrawing(canvas, child, alpha * group.Opacity);
            canvas.Restore();
            return;
        }
        var glyphDrawing = (GlyphRunDrawing)drawing;
        var run = glyphDrawing.GlyphRun;
        var brush = (SolidColorBrush)glyphDrawing.ForegroundBrush;
        var c = brush.Color;
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(c.R, c.G, c.B, (byte)Math.Clamp(Math.Round(c.A * brush.Opacity * alpha), 0, 255))
        };
        using var font = new SKFont(GetFace(run.GlyphTypeface), (float)run.FontRenderingEmSize)
        {
            Edging = SKFontEdging.Antialias, Subpixel = true, Hinting = SKFontHinting.None,
            Embolden = (run.GlyphTypeface.StyleSimulations & StyleSimulations.BoldSimulation) != 0,
            SkewX = (run.GlyphTypeface.StyleSimulations & StyleSimulations.ItalicSimulation) != 0 ? -.2f : 0
        };
        using var builder = new SKTextBlobBuilder();
        var buffer = builder.AllocatePositionedRun(font, run.GlyphIndices.Count);
        var glyphs = buffer.Glyphs;
        var positions = buffer.Positions;
        var advance = 0d;
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphs[i] = run.GlyphIndices[i];
            var offset = run.GlyphOffsets is { Count: > 0 } ? run.GlyphOffsets[i] : new Point();
            positions[i] = new SKPoint((float)(run.BaselineOrigin.X + advance + offset.X), (float)(run.BaselineOrigin.Y - offset.Y));
            advance += run.AdvanceWidths[i];
        }
        using var blob = builder.Build();
        if (blob is not null) canvas.DrawText(blob, 0, 0, paint);
    }

    internal static void DisposeFonts()
    {
        lock (FaceLock)
        {
            foreach (var face in Faces.Values) face.Dispose();
            Faces.Clear();
        }
    }
}



