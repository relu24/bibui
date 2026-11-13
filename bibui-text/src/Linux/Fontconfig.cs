using System.Runtime.InteropServices;

namespace Bibui.Text;

/// <summary>
/// The system's fonts on Linux, as fontconfig (libfontconfig.so.1) names them:
/// how a Linux platform sets up the text layer. Nothing in bibui's text calls it
/// on its own; a platform does, once, at start-up (the Linux <c>Bibui.App</c>
/// packages do in <c>BibuiApp.Open</c>, with <see cref="UseSystemFonts"/>). The
/// library is loaded by hand rather than imported, so a machine without it, or a
/// platform that is not Linux, simply has no answer instead of failing to start.
/// </summary>
public static unsafe class Fontconfig
{
    /// <summary>
    /// Everything the system's fonts give the text layer: the colour emoji face
    /// (<see cref="UseColorEmoji"/>), a face for any character the text's own
    /// lacks (<see cref="UseFallbackFonts"/>), and the monospace face for a theme's
    /// Mono slot (<see cref="UseMonospace"/>). What a Linux platform calls.
    /// </summary>
    public static void UseSystemFonts(Fonts fonts)
    {
        UseColorEmoji(fonts);
        UseFallbackFonts(fonts);
        UseMonospace(fonts);
    }

    /// <summary>
    /// Sets <paramref name="fonts"/>' monospace face (<see cref="Fonts.UseMonoFont"/>)
    /// to fontconfig's <c>monospace</c>, regular and bold, when its match is a
    /// monospace font and can be read; else leaves it, and the Mono slot stays the
    /// theme's. Read once a process.
    /// </summary>
    public static void UseMonospace(Fonts fonts)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        var (regular, bold) = MonospaceFonts();
        if (regular is not null) fonts.UseMonoFont(regular, bold);
    }

    /// <summary>
    /// The monospace font fontconfig matches (<c>monospace</c>), as a file path; ""
    /// when there is none: not Linux, no fontconfig, or a match that is not
    /// monospace. Asked the first time it is read, then kept for the process.
    /// </summary>
    public static string MonospaceFile => s_monospaceFile ??= MatchMonospace("monospace\0"u8).File;

    private static string? s_monospaceFile;
    private static (FreeType.FontData? Regular, FreeType.FontData? Bold)? s_mono;

    private static (FreeType.FontData? Regular, FreeType.FontData? Bold) MonospaceFonts()
    {
        lock (s_fontLock)
        {
            if (s_mono is { } read) return read;
            string file = MonospaceFile;
            FreeType.FontData? regular = null, bold = null;
            if (file.Length > 0)
            {
                regular = FaceOfFile(file, MatchMonospace("monospace\0"u8).Index);
                var (boldFile, boldIndex) = MatchMonospace("monospace:weight=bold\0"u8);
                if (boldFile.Length > 0) bold = FaceOfFile(boldFile, boldIndex);
            }
            s_mono = (regular, bold);
            return (regular, bold);
        }
    }

    /// <summary>
    /// Sets <paramref name="fonts"/>' cluster face to the system's colour emoji
    /// font, when fontconfig finds one and it can be read; else leaves it (the
    /// built-in Inter). The font is read once a process, however many
    /// <see cref="Fonts"/> it is handed to.
    /// </summary>
    public static void UseColorEmoji(Fonts fonts)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        if (ColorEmojiFont() is { } font) fonts.UseClusterFont(font);
    }

    /// <summary>
    /// Sets <paramref name="fonts"/>' fallback to the system's fonts: a character
    /// the text's face lacks (a box-drawing line in a font without one, a CJK
    /// ideograph, a script's letters) is set in the font fontconfig matches for it
    /// (<see cref="FallbackFont"/>), a monospace one for monospace text. With no
    /// fontconfig, nothing is set up.
    /// </summary>
    public static void UseFallbackFonts(Fonts fonts)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        if (Lib() is not null) fonts.UseFallbackFonts(FallbackFont);
    }

    /// <summary>
    /// The colour emoji font fontconfig matches (<c>emoji:color=true</c>), as a
    /// file path; "" when there is none: not Linux, no fontconfig, or no colour
    /// font installed. Asked the first time it is read, then kept for the process.
    /// </summary>
    public static string ColorEmojiFile => s_colorEmojiFile ??= MatchColorFile("emoji:color=true\0"u8);

    // Two threads that both find it unset both ask, and get the same answer.
    private static string? s_colorEmojiFile;

    // The colour emoji font's bytes, read once a process: every Fonts opens its
    // face from them (a runtime makes one, and tests make hundreds). Null when
    // there is no file or it could not be read, which is asked only once too.
    private static readonly Lock s_fontLock = new();
    private static FreeType.FontData? s_font;
    private static bool s_fontRead;

    private static FreeType.FontData? ColorEmojiFont()
    {
        lock (s_fontLock)
        {
            if (s_fontRead) return s_font;
            s_fontRead = true;
            string path = ColorEmojiFile;
            if (path.Length == 0) return null;
            s_font = ReadFont(path, 0);
            return s_font;
        }
    }

    /// <summary>
    /// The font fontconfig gives for <paramref name="codepoint"/>: its best match
    /// for <c>monospace</c> (when <paramref name="monospace"/>) or <c>sans-serif</c>
    /// with that character, else the first font in its sorted list that has it;
    /// null when no installed font has it, or there is no fontconfig. A face of a
    /// collection is that face (<see cref="FreeType.FontData.FaceIndex"/>). Each
    /// file is read once a process, and each answer kept, so asking again is a
    /// lookup. A <see cref="FallbackFontFinder"/>.
    /// </summary>
    public static FreeType.FontData? FallbackFont(int codepoint, bool monospace)
    {
        var fc = Lib();
        if (fc is null) return null;
        lock (s_fontLock)
        {
            long key = (long)codepoint << 1 | (monospace ? 1L : 0L);
            if (s_fallbacks.TryGetValue(key, out var known)) return known;
            var (file, index) = MatchCharacter(fc, codepoint, monospace);
            return s_fallbacks[key] = file.Length == 0 ? null : FaceOfFile(file, index);
        }
    }

    // What FallbackFont answered, by (code point << 1 | monospace), and the faces
    // it has read, by file and index: one FontData a face, so every Fonts opens it
    // once, from bytes read once a file. Under s_fontLock.
    private static readonly Dictionary<long, FreeType.FontData?> s_fallbacks = [];
    private static readonly Dictionary<(string File, int Index), FreeType.FontData?> s_faces = [];

    private static FreeType.FontData? FaceOfFile(string file, int index)
    {
        if (s_faces.TryGetValue((file, index), out var face)) return face;
        // Another face of a file already read is on the same bytes.
        foreach (var ((f, _), read) in s_faces)
            if (f == file && read is not null) return s_faces[(file, index)] = read.WithFaceIndex(index);
        return s_faces[(file, index)] = ReadFont(file, index);
    }

    // The file is the system's: one that is gone or unreadable leaves the system
    // without that face, not the app.
    private static FreeType.FontData? ReadFont(string path, int index)
    {
        try { return FreeType.FontData.FromFile(path).WithFaceIndex(index); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    // ── fontconfig ───────────────────────────────────────────────────────────

    // The file and face index of fontconfig's font for one character: its best
    // match for the family with that character in its charset, when the match has
    // it (fontconfig weighs a charset heavily but does not promise it), else the
    // first in its sorted list that has it; ("", 0) when none does.
    private static (string File, int Index) MatchCharacter(FcLib fc, int codepoint, bool monospace)
    {
        IntPtr pat = fc.PatternCreate();
        if (pat == 0) return ("", 0);
        IntPtr charset = fc.CharSetCreate();
        fixed (byte* family = monospace ? "monospace\0"u8 : "sans-serif\0"u8)
        fixed (byte* familyKey = "family\0"u8)
        fixed (byte* charsetKey = "charset\0"u8)
        {
            fc.PatternAddString(pat, familyKey, family);
            fc.CharSetAddChar(charset, (uint)codepoint);
            fc.PatternAddCharSet(pat, charsetKey, charset);
        }
        fc.CharSetDestroy(charset);   // the pattern holds its own reference
        fc.ConfigSubstitute(0, pat, 0);
        fc.DefaultSubstitute(pat);

        int result;
        var found = ("", 0);
        IntPtr match = fc.FontMatch(0, pat, &result);
        if (match != 0)
        {
            if (Has(fc, match, codepoint)) found = FileOf(fc, match);
            fc.PatternDestroy(match);
        }
        if (found.Item1.Length == 0)
        {
            // FcFontSet: int nfont, int sfont, FcPattern** fonts.
            IntPtr set = fc.FontSort(0, pat, 1, null, &result);
            if (set != 0)
            {
                int n = *(int*)set;
                IntPtr* fonts = *(IntPtr**)((byte*)set + 8);
                for (int i = 0; i < n && found.Item1.Length == 0; i++)
                    if (Has(fc, fonts[i], codepoint)) found = FileOf(fc, fonts[i]);
                fc.FontSetDestroy(set);
            }
        }
        fc.PatternDestroy(pat);
        return found;
    }

    // Whether a font fontconfig lists has the character, by its charset.
    private static bool Has(FcLib fc, IntPtr font, int codepoint)
    {
        IntPtr charset;
        fixed (byte* key = "charset\0"u8)
            return fc.PatternGetCharSet(font, key, 0, &charset) == 0 && fc.CharSetHasChar(charset, (uint)codepoint) != 0;
    }

    // A listed font's file and face index; ("", 0) when it names no file.
    private static (string File, int Index) FileOf(FcLib fc, IntPtr font)
    {
        byte* path = null;
        int index = 0;
        fixed (byte* fileKey = "file\0"u8)
        fixed (byte* indexKey = "index\0"u8)
        {
            if (fc.PatternGetString(font, fileKey, 0, &path) != 0 || path == null) return ("", 0);
            if (fc.PatternGetInteger(font, indexKey, 0, &index) != 0) index = 0;
        }
        // A variable font's named instance is index | instance << 16: the face is the low half.
        return (Marshal.PtrToStringUTF8((IntPtr)path) ?? "", index & 0xFFFF);
    }

    // The file of fontconfig's best match for a pattern, when that match is a
    // colour font. Fontconfig always answers with something, so a machine with
    // no colour emoji font gets a text font back: that is no answer here.
    private static string MatchColorFile(ReadOnlySpan<byte> pattern)
    {
        var fc = Lib();
        if (fc is null) return "";
        IntPtr pat;
        fixed (byte* p = pattern) pat = fc.NameParse(p);
        if (pat == 0) return "";
        fc.ConfigSubstitute(0, pat, 0);
        fc.DefaultSubstitute(pat);
        int result;
        IntPtr match = fc.FontMatch(0, pat, &result);
        fc.PatternDestroy(pat);
        if (match == 0) return "";

        string file = "";
        int color = 0;
        fixed (byte* colorKey = "color\0"u8)
        {
            if (fc.PatternGetBool(match, colorKey, 0, &color) == 0 && color != 0)
                file = FileOf(fc, match).File;
        }
        fc.PatternDestroy(match);
        return file;
    }

    // The file and face index of fontconfig's best match for a pattern, when that
    // match is monospace (FC_DUAL 90, FC_MONO 100, FC_CHARCELL 110); ("", 0) when not.
    private static (string File, int Index) MatchMonospace(ReadOnlySpan<byte> pattern)
    {
        var fc = Lib();
        if (fc is null) return ("", 0);
        IntPtr pat;
        fixed (byte* p = pattern) pat = fc.NameParse(p);
        if (pat == 0) return ("", 0);
        fc.ConfigSubstitute(0, pat, 0);
        fc.DefaultSubstitute(pat);
        int result;
        IntPtr match = fc.FontMatch(0, pat, &result);
        fc.PatternDestroy(pat);
        if (match == 0) return ("", 0);
        var found = ("", 0);
        int spacing = 0;
        fixed (byte* spacingKey = "spacing\0"u8)
        {
            if (fc.PatternGetInteger(match, spacingKey, 0, &spacing) == 0 && spacing >= 90)
                found = FileOf(fc, match);
        }
        fc.PatternDestroy(match);
        return found;
    }

    // libfontconfig's functions this class calls, found once a process; null when
    // there is no library, it lacks one of them, or FcInit fails. FcBool is an int;
    // FcResultMatch is 0; FcMatchPattern is 0. A null config is the current one,
    // which FcInit loads once for the process.
    private static FcLib? Lib()
    {
        if (s_libLoaded) return s_lib;
        lock (s_fontLock)
        {
            if (s_libLoaded) return s_lib;
            s_lib = FcLib.Load();
            s_libLoaded = true;
            return s_lib;
        }
    }

    private static FcLib? s_lib;
    private static volatile bool s_libLoaded;

    private sealed class FcLib
    {
        public delegate* unmanaged<byte*, IntPtr> NameParse;
        public delegate* unmanaged<IntPtr> PatternCreate;
        public delegate* unmanaged<IntPtr, byte*, byte*, int> PatternAddString;
        public delegate* unmanaged<IntPtr, byte*, IntPtr, int> PatternAddCharSet;
        public delegate* unmanaged<IntPtr, byte*, int, int*, int> PatternGetBool;
        public delegate* unmanaged<IntPtr, byte*, int, int*, int> PatternGetInteger;
        public delegate* unmanaged<IntPtr, byte*, int, byte**, int> PatternGetString;
        public delegate* unmanaged<IntPtr, byte*, int, IntPtr*, int> PatternGetCharSet;
        public delegate* unmanaged<IntPtr, void> PatternDestroy;
        public delegate* unmanaged<IntPtr> CharSetCreate;
        public delegate* unmanaged<IntPtr, uint, int> CharSetAddChar;
        public delegate* unmanaged<IntPtr, uint, int> CharSetHasChar;
        public delegate* unmanaged<IntPtr, void> CharSetDestroy;
        public delegate* unmanaged<IntPtr, IntPtr, int, int> ConfigSubstitute;
        public delegate* unmanaged<IntPtr, void> DefaultSubstitute;
        public delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr> FontMatch;
        public delegate* unmanaged<IntPtr, IntPtr, int, IntPtr*, int*, IntPtr> FontSort;
        public delegate* unmanaged<IntPtr, void> FontSetDestroy;

        public static FcLib? Load()
        {
            if (!OperatingSystem.IsLinux() || !NativeLibrary.TryLoad("libfontconfig.so.1", out IntPtr lib)) return null;
            bool ok = true;
            IntPtr Get(string name)
            {
                if (NativeLibrary.TryGetExport(lib, name, out IntPtr p)) return p;
                ok = false;
                return 0;
            }
            IntPtr init = Get("FcInit");
            var fc = new FcLib
            {
                NameParse = (delegate* unmanaged<byte*, IntPtr>)Get("FcNameParse"),
                PatternCreate = (delegate* unmanaged<IntPtr>)Get("FcPatternCreate"),
                PatternAddString = (delegate* unmanaged<IntPtr, byte*, byte*, int>)Get("FcPatternAddString"),
                PatternAddCharSet = (delegate* unmanaged<IntPtr, byte*, IntPtr, int>)Get("FcPatternAddCharSet"),
                PatternGetBool = (delegate* unmanaged<IntPtr, byte*, int, int*, int>)Get("FcPatternGetBool"),
                PatternGetInteger = (delegate* unmanaged<IntPtr, byte*, int, int*, int>)Get("FcPatternGetInteger"),
                PatternGetString = (delegate* unmanaged<IntPtr, byte*, int, byte**, int>)Get("FcPatternGetString"),
                PatternGetCharSet = (delegate* unmanaged<IntPtr, byte*, int, IntPtr*, int>)Get("FcPatternGetCharSet"),
                PatternDestroy = (delegate* unmanaged<IntPtr, void>)Get("FcPatternDestroy"),
                CharSetCreate = (delegate* unmanaged<IntPtr>)Get("FcCharSetCreate"),
                CharSetAddChar = (delegate* unmanaged<IntPtr, uint, int>)Get("FcCharSetAddChar"),
                CharSetHasChar = (delegate* unmanaged<IntPtr, uint, int>)Get("FcCharSetHasChar"),
                CharSetDestroy = (delegate* unmanaged<IntPtr, void>)Get("FcCharSetDestroy"),
                ConfigSubstitute = (delegate* unmanaged<IntPtr, IntPtr, int, int>)Get("FcConfigSubstitute"),
                DefaultSubstitute = (delegate* unmanaged<IntPtr, void>)Get("FcDefaultSubstitute"),
                FontMatch = (delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr>)Get("FcFontMatch"),
                FontSort = (delegate* unmanaged<IntPtr, IntPtr, int, IntPtr*, int*, IntPtr>)Get("FcFontSort"),
                FontSetDestroy = (delegate* unmanaged<IntPtr, void>)Get("FcFontSetDestroy"),
            };
            if (!ok || ((delegate* unmanaged<int>)init)() == 0) return null;
            return fc;
        }
    }
}
