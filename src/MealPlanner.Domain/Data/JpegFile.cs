using System.Buffers.Binary;

namespace MealPlanner.Domain.Data;

/// <summary>
/// A photo as a JPEG file, without what a camera saves with it: where and when it was taken, the camera's name, and a small
/// copy of the picture as it was before somebody cut a part off. The picture itself is not read, so it stays exactly as it
/// was, and no library is needed. For the recipe's form the browser does the same by drawing the photo again.
/// </summary>
public static class JpegFile
{
    // A JPEG is a row of parts. Each starts with FF and one byte that says what it is.
    private const byte Start = 0xD8, End = 0xD9, Picture = 0xDA, Comment = 0xFE, FirstNote = 0xE0, LastNote = 0xEF;

    /// <summary>From the FF it starts with, to after its last byte.</summary>
    private readonly record struct Part(byte Kind, int From, int To);

    /// <summary>
    /// The same picture with only what is needed to show it, or null for a file that isn't a JPEG with a picture in it. Which
    /// way up the photo is stays: a phone saves a photo lying on its side, with a note to turn it.
    /// </summary>
    public static byte[]? WithoutCameraData(ReadOnlySpan<byte> file)
    {
        if (file is not [0xFF, Start, ..]) return null;

        // What stands before the picture. The note on how to turn it can be anywhere in there, so all of it is read first.
        var before = new List<Part>();
        var turn = 0;
        var at = 2;
        for (;;)
        {
            if (PartAt(file, at) is not { } part || part.Kind == End) return null;   // cut off, or something else, or no picture
            at = part.From;
            if (part.Kind == Picture) break;
            if (turn == 0 && part.Kind == FirstNote + 1) turn = Turn(Inside(file, part));
            before.Add(part);
            at = part.To;
        }

        using var kept = new MemoryStream(file.Length + 64);
        kept.Write(file[..2]);
        var turned = turn is < 2 or > 8;   // a photo that is upright already needs no note
        foreach (var part in before)
        {
            if (!Needed(file, part)) continue;
            if (!turned && part.Kind != FirstNote)   // after the part a JPEG usually starts with
            {
                kept.Write(TurnNote(turn));
                turned = true;
            }
            kept.Write(file[part.From..part.To]);
        }
        if (!turned) kept.Write(TurnNote(turn));

        // The picture, in one pass or several. Among its bytes FF also starts a part, unless 00 or a restart mark follows it.
        for (;;)
        {
            var next = PartAt(file, at)!.Value.To;
            while (next < file.Length)
            {
                var mark = file[next..].IndexOf((byte)0xFF);
                if (mark < 0 || next + mark + 1 >= file.Length) next = file.Length;
                else if (file[next + mark + 1] is 0x00 or (>= 0xD0 and <= 0xD7)) next += mark + 2;
                else if (file[next + mark + 1] == 0xFF) next += mark + 1;
                else { next += mark; break; }
            }
            kept.Write(file[at..next]);

            // Between two passes there can be more parts. Whatever follows the end is left out: some phones put a video there.
            for (at = next; ; at = PartAt(file, at)!.Value.To)
            {
                if (PartAt(file, at) is not { } part) return kept.ToArray();   // the file stops here, and so does the picture
                at = part.From;
                if (part.Kind == Picture) break;
                if (Needed(file, part)) kept.Write(file[part.From..part.To]);
                if (part.Kind == End) return kept.ToArray();
            }
        }
    }

    /// <summary>The part that starts here. Null when the file is cut off, or holds something else here.</summary>
    private static Part? PartAt(ReadOnlySpan<byte> file, int at)
    {
        while (at + 1 < file.Length && file[at] == 0xFF && file[at + 1] == 0xFF) at++;   // any number of FF may come first
        if (at + 1 >= file.Length || file[at] != 0xFF) return null;
        var kind = file[at + 1];
        if (kind is End or 0x01 or (>= 0xD0 and <= 0xD7)) return new(kind, at, at + 2);   // these are their two bytes and no more
        if (kind is 0x00 or Start || at + 4 > file.Length) return null;
        var to = at + 2 + BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);   // the length counts its own two bytes
        return to >= at + 4 && to <= file.Length ? new(kind, at, to) : null;
    }

    private static ReadOnlySpan<byte> Inside(ReadOnlySpan<byte> file, Part part) => file[Math.Min(part.From + 4, part.To)..part.To];

    /// <summary>What a program needs to show the picture. Cameras, phones and photo editors add notes of their own: all left out.</summary>
    private static bool Needed(ReadOnlySpan<byte> file, Part part)
    {
        var inside = Inside(file, part);
        return part.Kind switch
        {
            Comment => false,
            FirstNote => inside.Length == 14 && inside.StartsWith("JFIF\0"u8),   // how large a dot is; with 14 bytes it has no small copy
            FirstNote + 2 => inside.StartsWith("ICC_PROFILE\0"u8),                // which colors the numbers stand for
            LastNote - 1 => inside.StartsWith("Adobe"u8),                         // how the colors are stored
            >= FirstNote and <= LastNote => false,                                // Exif, XMP and the like
            _ => true,
        };
    }

    /// <summary>What the camera's notes (Exif) say about turning the photo: 1 for upright, up to 8. 0 when they say nothing.</summary>
    private static int Turn(ReadOnlySpan<byte> inside)
    {
        if (!inside.StartsWith("Exif\0\0"u8)) return 0;
        var notes = inside[6..];
        var smallestFirst = notes.StartsWith("II*\0"u8);   // the order of the bytes in a number
        if (notes.Length < 8 || (!smallestFirst && !notes.StartsWith("MM\0*"u8))) return 0;
        uint Number(ReadOnlySpan<byte> bytes) => bytes.Length switch
        {
            2 => smallestFirst ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes),
            _ => smallestFirst ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes),
        };

        // A list of notes of 12 bytes each: what it is about, the kind of number, how many, and the number itself.
        var list = Number(notes[4..8]);
        if (list > notes.Length - 2) return 0;
        var count = (int)Number(notes.Slice((int)list, 2));
        for (var note = (int)list + 2; count > 0 && note + 12 <= notes.Length; count--, note += 12)
        {
            if (Number(notes.Slice(note, 2)) != 0x0112) continue;
            var turn = Number(notes.Slice(note + 8, Number(notes.Slice(note + 2, 2)) == 3 ? 2 : 4));
            return turn is >= 1 and <= 8 ? (int)turn : 0;
        }
        return 0;
    }

    /// <summary>The one note that is kept, written anew: how to turn the photo.</summary>
    private static byte[] TurnNote(int turn) =>
    [
        0xFF, FirstNote + 1, 0, 34, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8,   // numbers with their largest byte first
        0, 1,                                                                   // a list of one note:
        0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)turn, 0, 0,                      // turn it this way
        0, 0, 0, 0,                                                             // and no list after this one
    ];
}
