using System;

namespace BluePrinceNotes.Notes;

/// <summary>
/// Markdown check list items: a line that starts with "[ ] " or "[x] ", perhaps indented, perhaps after a "- ", "* " or
/// "+ ". They stay plain text in the note; the editor draws a box in place of the marker, and the caret treats the
/// marker as one unit. In the text being edited, a line also starts after a picture.
/// </summary>
internal static class Checklist
{
    /// <summary>An item's marker, from its bullet or bracket up to the item's text.</summary>
    public readonly struct Mark
    {
        public readonly int LineStart, Start, Box, End;  // Box: the character between the brackets
        public Mark(int lineStart, int start, int box) { LineStart = lineStart; Start = start; Box = box; End = box + 3; }
    }

    public static bool StartsLine(string text, int i) => i == 0 || text[i - 1] == '\n' || NoteImages.IsImage(text[i - 1]);

    public static bool IsChecked(string text, in Mark m) => text[m.Box] != ' ';

    /// <summary>The marker of the line that starts at <paramref name="lineStart"/>.</summary>
    public static bool TryParse(string text, int lineStart, out Mark mark)
    {
        mark = default;
        int i = lineStart;
        while (i < text.Length && text[i] == ' ') i++;
        int start = i;
        if (i + 1 < text.Length && text[i] is ('-' or '*' or '+') && text[i + 1] == ' ') i += 2;
        if (i + 3 >= text.Length || text[i] != '[' || text[i + 2] != ']' || text[i + 3] != ' ') return false;
        if (text[i + 1] is not (' ' or 'x' or 'X')) return false;
        mark = new Mark(lineStart, start, i + 1);
        return true;
    }

    /// <summary>The marker of the line that position i is on.</summary>
    public static bool TryFind(string text, int i, out Mark mark)
    {
        i = Math.Clamp(i, 0, text.Length);
        while (!StartsLine(text, i)) i--;
        return TryParse(text, i, out mark);
    }

    /// <summary>What a new item under this one starts with: the same indent and bullet, and an empty box.</summary>
    public static string NextPrefix(string text, in Mark m) => text.Substring(m.LineStart, m.Box - m.LineStart) + " ] ";
}
