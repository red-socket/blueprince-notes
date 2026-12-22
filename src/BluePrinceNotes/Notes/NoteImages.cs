using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace BluePrinceNotes.Notes;

/// <summary>
/// The pictures in notes. Each is a PNG file in the images folder, and a note's text refers to it with a marker,
/// "[image:name.png]". While a note is being edited, each marker is a single character from Unicode's private use
/// area, so the caret, the selection, Backspace and undo treat a picture as one thing. Those characters only mean
/// something in this session: they are turned back into markers before the text is stored or copied.
///
/// A marker whose file is missing or unreadable stays plain text, so nothing is lost if the file comes back.
/// Deleting a note deletes its pictures' files (Discard, then DeleteDiscarded once the notes are saved), except those
/// another note or the clipboard still refers to.
/// </summary>
internal sealed class NoteImages
{
    private const char First = '\uE000', Last = '\uF8FF';
    private const int MaxStoredSide = 1920;  // bigger screenshots are scaled down

    private static readonly Regex Marker = new(@"\[image:([A-Za-z0-9_-]{1,80}\.png)\]", RegexOptions.CultureInvariant);

    public readonly struct Info
    {
        public readonly string Path;
        public readonly int Width, Height;
        public Info(string path, int width, int height) { Path = path; Width = width; Height = height; }
    }

    private readonly string _folder;
    private readonly List<(string name, Info info)> _known = new();   // index = character - First
    private readonly Dictionary<string, char> _byName = new(StringComparer.Ordinal);

    public NoteImages(string folder) => _folder = folder;

    /// <summary>A character that stands for a picture in the text being edited.</summary>
    public static bool IsImage(char c) => c >= First && c <= Last;

    public static bool HasMarker(string text) => !string.IsNullOrEmpty(text) && Marker.IsMatch(text);

    /// <summary>Stored text without its picture markers (for titles and search).</summary>
    public static string WithoutMarkers(string text) =>
        string.IsNullOrEmpty(text) || !text.Contains("[image:") ? text ?? "" : Marker.Replace(text, "\n");

    public bool TryGet(char c, out Info info)
    {
        int i = c - First;
        bool ok = IsImage(c) && i < _known.Count;
        info = ok ? _known[i].info : default;
        return ok;
    }

    /// <summary>Drops private use characters, so that text from outside can't be taken for a picture.</summary>
    public static string Strip(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        int i = 0;
        while (i < text.Length && !IsImage(text[i])) i++;
        if (i == text.Length) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (!IsImage(c)) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>Stored text to text for editing: markers become picture characters.</summary>
    public string ToEditing(string text)
    {
        text = Strip(text);
        if (!text.Contains("[image:")) return text;
        return Marker.Replace(text, ToCharacter);
    }

    private string ToCharacter(Match m) => Register(m.Groups[1].Value, out char c) ? c.ToString() : m.Value;

    /// <summary>Text being edited to text for storing or copying: picture characters become markers.</summary>
    public string ToStored(string text)
    {
        StringBuilder sb = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (IsImage(c) && c - First < _known.Count)
            {
                sb ??= new StringBuilder(text, 0, i, text.Length + 64);
                sb.Append("[image:").Append(_known[c - First].name).Append(']');
            }
            else sb?.Append(c);
        }
        return sb?.ToString() ?? text;
    }

    private readonly HashSet<string> _discarded = new(StringComparer.OrdinalIgnoreCase);

    public bool HasDiscarded => _discarded.Count > 0;

    /// <summary>The names of the pictures in a stored text.</summary>
    public static void CollectNames(string text, ISet<string> names)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("[image:")) return;
        foreach (Match m in Marker.Matches(text)) names.Add(m.Groups[1].Value);
    }

    /// <summary>These pictures' note was deleted: DeleteDiscarded may delete their files.</summary>
    public void Discard(IEnumerable<string> names) => _discarded.UnionWith(names);

    /// <summary>
    /// Deletes the discarded pictures' files. One that a note still uses is kept for good; one that is only on the
    /// clipboard, or can't be deleted now, is looked at again next time. Call it when the notes are saved and none is
    /// being edited (its undo history may hold pictures).
    /// </summary>
    public void DeleteDiscarded(IEnumerable<Note> notes, string clipboard, Action<string> warn)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in notes) CollectNames(n.Text, used);
        _discarded.ExceptWith(used);
        var copied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectNames(clipboard, copied);
        foreach (var name in new List<string>(_discarded))
        {
            if (copied.Contains(name)) continue;
            try
            {
                var path = Path.Combine(_folder, name);
                if (File.Exists(path)) File.Delete(path);
                _byName.Remove(name);  // pasted later, its marker stays plain text
                _discarded.Remove(name);
            }
            catch (Exception e)
            {
                warn($"couldn't delete the picture {name}: {e.Message}");
            }
        }
    }

    private bool Register(string name, out char c)
    {
        if (_byName.TryGetValue(name, out c)) return true;
        var path = Path.Combine(_folder, name);
        if (_known.Count > Last - First || !Picture.TryPngSize(path, out int w, out int h)) return false;
        c = (char)(First + _known.Count);
        _known.Add((name, new Info(path, w, h)));
        _byName[name] = c;
        return true;
    }

    /// <summary>Writes a picture to the images folder and returns its character. Throws if it can't be saved.</summary>
    public char Save(Picture picture)
    {
        var (w, h) = Picture.Fit(picture.Width, picture.Height, MaxStoredSide, MaxStoredSide);
        var png = picture.Shrink(w, h).ToPng();
        Directory.CreateDirectory(_folder);
        var name = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png";
        var path = Path.Combine(_folder, name);
        // Complete before it gets its name, as with notes.json.
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(png, 0, png.Length);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path);
        if (!Register(name, out char c)) throw new IOException("the picture can't be read back");
        return c;
    }
}
