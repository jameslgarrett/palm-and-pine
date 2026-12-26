using System.Text;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>
/// A photo like the ones from a phone: large, saved lying on its side with a note to turn it, and with the camera's name in
/// it. It is drawn here, so there is no real photo in this project.
/// </summary>
public static class PretendPhoto
{
    public const string Camera = "Pretend Phone";

    /// <summary>Upright it is 1600 × 2400, with a blue cloth at the top, a plate in the middle and a wooden table below.</summary>
    private const string Drawing = """
        <body style="margin:0"><svg xmlns="http://www.w3.org/2000/svg" width="2400" height="1600"><g transform="translate(0 1600) rotate(-90)">
        <rect width="1600" height="2400" fill="#a9713f"/><g stroke="#94602f" stroke-width="10"><path d="M0 1450H1600M0 1850H1600M0 2250H1600"/></g>
        <rect width="1600" height="900" fill="#3f6fb0"/><g stroke="#6f97cc" stroke-width="26"><path d="M0 150H1600M0 450H1600M0 750H1600M250 0V900M800 0V900M1350 0V900"/></g>
        <circle cx="800" cy="1230" r="640" fill="#00000022"/><circle cx="800" cy="1200" r="630" fill="#f7f4ec"/><circle cx="800" cy="1200" r="500" fill="#ece6d8"/>
        <g fill="#c4502b"><ellipse cx="620" cy="1090" rx="210" ry="130"/><ellipse cx="980" cy="1130" rx="220" ry="135"/><ellipse cx="780" cy="1390" rx="230" ry="130"/></g>
        <g fill="#e0793f"><ellipse cx="600" cy="1060" rx="140" ry="66"/><ellipse cx="960" cy="1100" rx="145" ry="68"/><ellipse cx="760" cy="1360" rx="150" ry="66"/></g>
        <g fill="#ffd93b" stroke="#e0a800" stroke-width="14"><circle cx="800" cy="920" r="84"/><circle cx="480" cy="1330" r="80"/><circle cx="1110" cy="1360" r="86"/></g>
        <g fill="#4c8c3b"><circle cx="720" cy="1230" r="26"/><circle cx="880" cy="1260" r="22"/><circle cx="1150" cy="960" r="24"/><circle cx="520" cy="900" r="22"/><circle cx="960" cy="1540" r="24"/></g>
        </g></svg></body>
        """;

    public static async Task<byte[]> TakeAsync(IBrowser browser)
    {
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 2400, Height = 1600 } });
        await page.SetContentAsync(Drawing);
        var jpeg = await page.ScreenshotAsync(new() { Type = ScreenshotType.Jpeg, Quality = 90 });
        await page.CloseAsync();
        return [.. jpeg[..2], .. CameraData(), .. jpeg[2..]];
    }

    /// <summary>
    /// A file with the same parts and a picture of one made-up byte, for tests that look at what is kept and not at the photo.
    /// </summary>
    public static byte[] Small(byte picture) => [0xFF, 0xD8, .. CameraData(), 0xFF, 0xDA, 0, 2, picture, 0xFF, 0xD9];

    /// <summary>The block of data (Exif) a camera puts at the start of a JPEG.</summary>
    private static byte[] CameraData()
    {
        byte[] data =
        [
            .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8,                        // the numbers in it have their largest byte first
            0, 2,                                                             // two entries:
            0x01, 0x10, 0, 2, 0, 0, 0, (byte)(Camera.Length + 1), 0, 0, 0, 38,   // the camera's name, which is after the entries
            0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0,                         // turn it to the right to look at it
            0, 0, 0, 0, .. Encoding.ASCII.GetBytes(Camera), 0,
        ];
        return [0xFF, 0xE1, 0, (byte)(data.Length + 2), .. data];
    }
}
