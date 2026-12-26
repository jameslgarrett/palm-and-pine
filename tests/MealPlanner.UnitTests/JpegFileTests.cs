using System.Text;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>
/// What is left of a photo file when it is kept without the browser drawing it again, as when Claude sends one. The files
/// here are put together by hand, part by part, so the "pictures" are a few made-up bytes.
/// </summary>
public sealed class JpegFileTests
{
    private const string Camera = "Pretend Phone", Place = "Springfield";
    private static readonly byte[] Start = [0xFF, 0xD8], End = [0xFF, 0xD9];
    private static readonly byte[] Jfif = Part(0xE0, "JFIF\0", 1, 1, 0, 0, 72, 0, 72, 0, 0);
    private static readonly byte[] Colors = Part(0xE2, "ICC_PROFILE\0", 1, 1, 9, 9, 9);
    private static readonly byte[] Tables = [.. Part(0xDB, "", 0, 16, 11, 10), .. Part(0xC0, "", 8, 0, 1, 0, 1, 1, 1, 0x11, 0), .. Part(0xC4, "", 0, 1, 2)];

    /// <summary>A pass over the picture. Among its bytes are an FF that is a number (00 follows) and a restart mark (D0).</summary>
    private static readonly byte[] Pass = [.. Part(0xDA, "", 1, 1, 0, 0, 63, 0), 0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56];

    [Fact]
    public void Only_what_shows_the_picture_is_kept()
    {
        byte[] file =
        [
            .. Start, .. Jfif, .. CameraNotes(turn: 1),
            .. Part(0xE1, $"http://ns.adobe.com/xap/1.0/\0<x:xmpmeta>{Place}</x:xmpmeta>"),
            .. Colors, .. Part(0xE2, "MPF\0", 1, 2, 3), .. Part(0xED, $"Photoshop 3.0\0{Place}"), .. Part(0xFE, $"Taken in {Place}"),
            .. Tables, .. Pass, .. End, .. "A video that the phone put after the photo"u8,
        ];

        Assert.Equal([.. Start, .. Jfif, .. Colors, .. Tables, .. Pass, .. End], Kept(file));
    }

    [Theory]
    [InlineData(6, false)]   // as a phone held upright saves it
    [InlineData(8, true)]
    [InlineData(3, true)]
    public void A_photo_stays_the_way_up_it_was(int turn, bool smallestByteFirst)
    {
        byte[] file = [.. Start, .. Jfif, .. Colors, .. CameraNotes(turn, smallestByteFirst), .. Tables, .. Pass, .. End];

        var kept = Kept(file);

        Assert.Equal([.. Start, .. Jfif, .. TurnNote(turn), .. Colors, .. Tables, .. Pass, .. End], kept);
        Assert.DoesNotContain(Camera, Encoding.Latin1.GetString(kept));
        Assert.Equal(kept, Kept(kept));   // kept once more, it is the same file
    }

    /// <summary>Phones start a file with their notes. Then the one that stays is the first part, too.</summary>
    [Fact]
    public void The_note_to_turn_a_photo_is_all_that_stays_of_the_cameras_notes()
    {
        byte[] file = [.. Start, .. CameraNotes(turn: 6), .. Tables, .. Pass, .. End];

        Assert.Equal([.. Start, .. TurnNote(6), .. Tables, .. Pass, .. End], Kept(file));
    }

    [Theory]
    [InlineData(1)]   // upright already
    [InlineData(0)]   // not a way to turn a photo
    [InlineData(9)]
    public void A_photo_that_is_upright_gets_no_note(int turn)
    {
        byte[] file = [.. Start, .. CameraNotes(turn), .. Tables, .. Pass, .. End];

        Assert.Equal([.. Start, .. Tables, .. Pass, .. End], Kept(file));
    }

    /// <summary>The part between the passes holds FF D9, which ends a file anywhere else, and a comment follows it.</summary>
    [Fact]
    public void A_picture_in_several_passes_is_kept_whole()
    {
        var between = Part(0xC4, "", 0, 0xFF, 0xD9, 7);
        byte[] file = [.. Start, .. Tables, .. Pass, .. between, .. Part(0xFE, Place), 0xFF, .. Pass, .. End, 1, 2, 3];

        Assert.Equal([.. Start, .. Tables, .. Pass, .. between, .. Pass, .. End], Kept(file));
    }

    [Fact]
    public void A_file_that_stops_early_keeps_the_picture_it_has()
    {
        byte[] file = [.. Start, .. CameraNotes(turn: 1), .. Tables, .. Pass];

        Assert.Equal([.. Start, .. Tables, .. Pass], Kept(file));
    }

    [Theory]
    [InlineData("nothing", "")]
    [InlineData("a web page", "3C7363726970743E616C6572742831293C2F7363726970743E")]
    [InlineData("a PNG", "89504E470D0A1A0A0000000D49484452")]
    [InlineData("only the first bytes of a JPEG", "FFD8FF")]
    [InlineData("a start and an end without a picture", "FFD8FFD9")]
    [InlineData("notes without a picture", "FFD8FFE000104A46494600010100000100010000")]
    [InlineData("a part that says it is longer than the file", "FFD8FFE0FFFF4A464946")]
    [InlineData("something else after the start", "FFD8FF010203")]
    [InlineData("a second start", "FFD8FFD8FFDA0002FFD9")]
    public void What_is_not_a_photo_is_not_kept(string what, string bytes)
    {
        Assert.NotEmpty(what);
        Assert.Null(JpegFile.WithoutCameraData(Convert.FromHexString(bytes)));
        Assert.Equal((null, RecipePhotos.NotAJpeg), RecipePhotos.Ready(Convert.FromHexString(bytes)));
    }

    [Fact]
    public void Only_a_photo_of_a_sensible_size_is_made_ready()
    {
        byte[] file = [.. Start, .. Tables, .. Pass, .. End];

        Assert.Equal((null, RecipePhotos.TooLarge), RecipePhotos.Ready([.. file, .. new byte[RecipePhoto.LargestFile]]));
        Assert.Equal(file, RecipePhotos.Ready([.. file, .. new byte[RecipePhoto.LargestFile - file.Length]]).Jpeg);   // what follows the end is left out
    }

    // ---- Helpers ----

    private static byte[] Kept(byte[] file)
    {
        var kept = JpegFile.WithoutCameraData(file);
        Assert.NotNull(kept);
        return kept;
    }

    /// <summary>One part of a JPEG: FF, what it is, how long it is, and what is in it.</summary>
    private static byte[] Part(byte kind, string text, params byte[] more)
    {
        byte[] inside = [.. Encoding.Latin1.GetBytes(text), .. more];
        return [0xFF, kind, (byte)((inside.Length + 2) >> 8), (byte)(inside.Length + 2), .. inside];
    }

    /// <summary>What a camera notes down (Exif): its name, and how to turn the photo. A number's bytes can be in either order.</summary>
    private static byte[] CameraNotes(int turn, bool smallestByteFirst = false)
    {
        byte[] Two(int number) => smallestByteFirst ? [(byte)number, (byte)(number >> 8)] : [(byte)(number >> 8), (byte)number];
        byte[] Four(int number) => smallestByteFirst ? [.. Two(number), 0, 0] : [0, 0, .. Two(number)];
        return Part(0xE1, smallestByteFirst ? "Exif\0\0II*\0" : "Exif\0\0MM\0*",
        [
            .. Four(8), .. Two(2),                                             // a list of two notes starts at byte 8
            .. Two(0x0110), .. Two(2), .. Four(Camera.Length + 1), .. Four(38),   // the camera's name, which is after the list
            .. Two(0x0112), .. Two(3), .. Four(1), .. Two(turn), 0, 0,            // how to turn the photo
            .. Four(0), .. Encoding.Latin1.GetBytes(Camera), 0,
        ]);
    }

    /// <summary>The same notes with only the one about turning, as the app writes them.</summary>
    private static byte[] TurnNote(int turn) => Part(0xE1, "Exif\0\0MM\0*", 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)turn, 0, 0, 0, 0, 0, 0);
}
