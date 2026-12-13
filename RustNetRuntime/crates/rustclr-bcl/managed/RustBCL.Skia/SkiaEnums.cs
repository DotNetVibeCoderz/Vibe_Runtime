// Generated from SkiaSharp 3.119 (enum names and values).
#pragma warning disable CS1591
using System;

namespace SkiaSharp
{
    public enum GRBackend
    {
        Metal = 0,
        OpenGL = 1,
        Vulkan = 2,
        Dawn = 3,
        Direct3D = 4,
        Unsupported = 5,
    }

    [Flags]
    public enum GRBackendState : uint
    {
        None = 0x0,
        All = 0xFFFFFFFF,
    }

    [Flags]
    public enum GRGlBackendState : uint
    {
        None = 0x0,
        RenderTarget = 0x1,
        TextureBinding = 0x2,
        View = 0x4,
        Blend = 0x8,
        MSAAEnable = 0x10,
        Vertex = 0x20,
        Stencil = 0x40,
        PixelStore = 0x80,
        Program = 0x100,
        FixedFunction = 0x200,
        Misc = 0x400,
        PathRendering = 0x800,
        All = 0xFFFF,
    }

    public enum GRSurfaceOrigin
    {
        TopLeft = 0,
        BottomLeft = 1,
    }

    public enum SKAlphaType
    {
        Unknown = 0,
        Opaque = 1,
        Premul = 2,
        Unpremul = 3,
    }

    [Flags]
    public enum SKBitmapAllocFlags
    {
        None = 0,
        ZeroPixels = 1,
    }

    public enum SKBlendMode
    {
        Clear = 0,
        Src = 1,
        Dst = 2,
        SrcOver = 3,
        DstOver = 4,
        SrcIn = 5,
        DstIn = 6,
        SrcOut = 7,
        DstOut = 8,
        SrcATop = 9,
        DstATop = 10,
        Xor = 11,
        Plus = 12,
        Modulate = 13,
        Screen = 14,
        Overlay = 15,
        Darken = 16,
        Lighten = 17,
        ColorDodge = 18,
        ColorBurn = 19,
        HardLight = 20,
        SoftLight = 21,
        Difference = 22,
        Exclusion = 23,
        Multiply = 24,
        Hue = 25,
        Saturation = 26,
        Color = 27,
        Luminosity = 28,
    }

    public enum SKBlurStyle
    {
        Normal = 0,
        Solid = 1,
        Outer = 2,
        Inner = 3,
    }

    public enum SKCanvasSaveLayerRecFlags
    {
        None = 0,
        PreserveLcdText = 2,
        InitializeWithPrevious = 4,
        F16ColorType = 16,
    }

    public enum SKClipOperation
    {
        Difference = 0,
        Intersect = 1,
    }

    public enum SKCodecAnimationBlend
    {
        SrcOver = 0,
        Src = 1,
    }

    public enum SKCodecAnimationDisposalMethod
    {
        Keep = 1,
        RestoreBackgroundColor = 2,
        RestorePrevious = 3,
    }

    public enum SKCodecResult
    {
        Success = 0,
        IncompleteInput = 1,
        ErrorInInput = 2,
        InvalidConversion = 3,
        InvalidScale = 4,
        InvalidParameters = 5,
        InvalidInput = 6,
        CouldNotRewind = 7,
        InternalError = 8,
        Unimplemented = 9,
    }

    public enum SKCodecScanlineOrder
    {
        TopDown = 0,
        BottomUp = 1,
    }

    public enum SKColorChannel
    {
        R = 0,
        G = 1,
        B = 2,
        A = 3,
    }

    public enum SKColorType
    {
        Unknown = 0,
        Alpha8 = 1,
        Rgb565 = 2,
        Argb4444 = 3,
        Rgba8888 = 4,
        Rgb888x = 5,
        Bgra8888 = 6,
        Rgba1010102 = 7,
        Rgb101010x = 8,
        Gray8 = 9,
        RgbaF16 = 10,
        RgbaF16Clamped = 11,
        RgbaF32 = 12,
        Rg88 = 13,
        AlphaF16 = 14,
        RgF16 = 15,
        Alpha16 = 16,
        Rg1616 = 17,
        Rgba16161616 = 18,
        Bgra1010102 = 19,
        Bgr101010x = 20,
        Bgr101010xXR = 21,
        Srgba8888 = 22,
        R8Unorm = 23,
        Rgba10x6 = 24,
    }

    public enum SKEncodedImageFormat
    {
        Bmp = 0,
        Gif = 1,
        Ico = 2,
        Jpeg = 3,
        Png = 4,
        Wbmp = 5,
        Webp = 6,
        Pkm = 7,
        Ktx = 8,
        Astc = 9,
        Dng = 10,
        Heif = 11,
        Avif = 12,
        Jpegxl = 13,
    }

    public enum SKEncodedOrigin
    {
        TopLeft = 1,
        TopRight = 2,
        BottomRight = 3,
        BottomLeft = 4,
        LeftTop = 5,
        RightTop = 6,
        RightBottom = 7,
        LeftBottom = 8,
        Default = 1,
    }

    public enum SKFilterMode
    {
        Nearest = 0,
        Linear = 1,
    }

    public enum SKFilterQuality
    {
        None = 0,
        Low = 1,
        Medium = 2,
        High = 3,
    }

    public enum SKFontEdging
    {
        Alias = 0,
        Antialias = 1,
        SubpixelAntialias = 2,
    }

    public enum SKFontHinting
    {
        None = 0,
        Slight = 1,
        Normal = 2,
        Full = 3,
    }

    public enum SKFontStyleSlant
    {
        Upright = 0,
        Italic = 1,
        Oblique = 2,
    }

    public enum SKFontStyleWeight
    {
        Invisible = 0,
        Thin = 100,
        ExtraLight = 200,
        Light = 300,
        Normal = 400,
        Medium = 500,
        SemiBold = 600,
        Bold = 700,
        ExtraBold = 800,
        Black = 900,
        ExtraBlack = 1000,
    }

    public enum SKFontStyleWidth
    {
        UltraCondensed = 1,
        ExtraCondensed = 2,
        Condensed = 3,
        SemiCondensed = 4,
        Normal = 5,
        SemiExpanded = 6,
        Expanded = 7,
        ExtraExpanded = 8,
        UltraExpanded = 9,
    }

    public enum SKHighContrastConfigInvertStyle
    {
        NoInvert = 0,
        InvertBrightness = 1,
        InvertLightness = 2,
    }

    public enum SKImageCachingHint
    {
        Allow = 0,
        Disallow = 1,
    }

    public enum SKJpegEncoderAlphaOption
    {
        Ignore = 0,
        BlendOnBlack = 1,
    }

    public enum SKJpegEncoderDownsample
    {
        Downsample420 = 0,
        Downsample422 = 1,
        Downsample444 = 2,
    }

    public enum SKLatticeRectType
    {
        Default = 0,
        Transparent = 1,
        FixedColor = 2,
    }

    public enum SKMipmapMode
    {
        None = 0,
        Nearest = 1,
        Linear = 2,
    }

    public enum SKPaintHinting
    {
        NoHinting = 0,
        Slight = 1,
        Normal = 2,
        Full = 3,
    }

    public enum SKPaintStyle
    {
        Fill = 0,
        Stroke = 1,
        StrokeAndFill = 2,
    }

    public enum SKPath1DPathEffectStyle
    {
        Translate = 0,
        Rotate = 1,
        Morph = 2,
    }

    public enum SKPathAddMode
    {
        Append = 0,
        Extend = 1,
    }

    public enum SKPathArcSize
    {
        Small = 0,
        Large = 1,
    }

    public enum SKPathConvexity
    {
        Unknown = 0,
        Convex = 1,
        Concave = 2,
    }

    public enum SKPathDirection
    {
        Clockwise = 0,
        CounterClockwise = 1,
    }

    public enum SKPathFillType
    {
        Winding = 0,
        EvenOdd = 1,
        InverseWinding = 2,
        InverseEvenOdd = 3,
    }

    [Flags]
    public enum SKPathMeasureMatrixFlags
    {
        GetPosition = 1,
        GetTangent = 2,
        GetPositionAndTangent = 3,
    }

    public enum SKPathOp
    {
        Difference = 0,
        Intersect = 1,
        Union = 2,
        Xor = 3,
        ReverseDifference = 4,
    }

    [Flags]
    public enum SKPathSegmentMask
    {
        Line = 1,
        Quad = 2,
        Conic = 4,
        Cubic = 8,
    }

    public enum SKPathVerb
    {
        Move = 0,
        Line = 1,
        Quad = 2,
        Conic = 3,
        Cubic = 4,
        Close = 5,
        Done = 6,
    }

    public enum SKPixelGeometry
    {
        Unknown = 0,
        RgbHorizontal = 1,
        BgrHorizontal = 2,
        RgbVertical = 3,
        BgrVertical = 4,
    }

    [Flags]
    public enum SKPngEncoderFilterFlags
    {
        NoFilters = 0,
        None = 8,
        Sub = 16,
        Up = 32,
        Avg = 64,
        Paeth = 128,
        AllFilters = 248,
    }

    public enum SKPointMode
    {
        Points = 0,
        Lines = 1,
        Polygon = 2,
    }

    public enum SKRegionOperation
    {
        Difference = 0,
        Intersect = 1,
        Union = 2,
        XOR = 3,
        ReverseDifference = 4,
        Replace = 5,
    }

    public enum SKRoundRectCorner
    {
        UpperLeft = 0,
        UpperRight = 1,
        LowerRight = 2,
        LowerLeft = 3,
    }

    public enum SKRoundRectType
    {
        Empty = 0,
        Rect = 1,
        Oval = 2,
        Simple = 3,
        NinePatch = 4,
        Complex = 5,
    }

    public enum SKShaderTileMode
    {
        Clamp = 0,
        Repeat = 1,
        Mirror = 2,
        Decal = 3,
    }

    public enum SKStrokeCap
    {
        Butt = 0,
        Round = 1,
        Square = 2,
    }

    public enum SKStrokeJoin
    {
        Miter = 0,
        Round = 1,
        Bevel = 2,
    }

    [Flags]
    public enum SKSurfacePropsFlags
    {
        None = 0,
        UseDeviceIndependentFonts = 1,
    }

    public enum SKTextAlign
    {
        Left = 0,
        Center = 1,
        Right = 2,
    }

    public enum SKTextEncoding
    {
        Utf8 = 0,
        Utf16 = 1,
        Utf32 = 2,
        GlyphId = 3,
    }

    public enum SKTrimPathEffectMode
    {
        Normal = 0,
        Inverted = 1,
    }

    public enum SKVertexMode
    {
        Triangles = 0,
        TriangleStrip = 1,
        TriangleFan = 2,
    }

    public enum SKWebpEncoderCompression
    {
        Lossy = 0,
        Lossless = 1,
    }

    public enum SKZeroInitialized
    {
        Yes = 0,
        No = 1,
    }

}
