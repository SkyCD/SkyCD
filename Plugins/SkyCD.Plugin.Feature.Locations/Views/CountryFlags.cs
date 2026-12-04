using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>
/// Country flag artwork sourced from FlagKit (https://github.com/madebybowtie/FlagKit, MIT).
/// The flags are rasterized into a single sprite beside the plugin so rendering never depends on
/// platform emoji support or an SVG renderer.
/// </summary>
internal static class CountryFlags
{
    private const int CellWidth = 42;
    private const int CellHeight = 30;
    private const int Columns = 16;

    // Two-letter ISO 3166-1 codes in sprite order, one row per sixteen cells.
    private const string Codes =
        "AD,AE,AF,AG,AI,AL,AM,AO,AR,AS,AT,AU,AW,AX,AZ,BA,BB,BD,BE,BF,BG,BH,BI,BJ,BL,BM,BN,BO,BR,BS,BT,BV,BW,BY,BZ," +
        "CA,CC,CD,CF,CG,CH,CI,CK,CL,CM,CN,CO,CR,CU,CV,CW,CX,CY,CZ,DE,DJ,DK,DM,DO,DZ,EC,EE,EG,ER,ES,ET,EU,FI,FJ,FK," +
        "FM,FO,FR,GA,GB,GD,GE,GF,GG,GH,GI,GL,GM,GN,GP,GQ,GR,GS,GT,GU,GW,GY,HK,HM,HN,HR,HT,HU,ID,IE,IL,IM,IN,IO,IQ," +
        "IR,IS,IT,JE,JM,JO,JP,KE,KG,KH,KI,KM,KN,KP,KR,KW,KY,KZ,LA,LB,LC,LI,LK,LR,LS,LT,LU,LV,LY,MA,MC,MD,ME,MF,MG," +
        "MH,MK,ML,MM,MN,MO,MP,MQ,MR,MS,MT,MU,MV,MW,MX,MY,MZ,NA,NC,NE,NF,NG,NI,NL,NO,NP,NR,NU,NZ,OM,PA,PE,PF,PG,PH," +
        "PK,PL,PM,PN,PR,PS,PT,PW,PY,QA,RE,RO,RS,RU,RW,SA,SB,SC,SD,SE,SG,SH,SI,SJ,SK,SL,SM,SN,SO,SR,SS,ST,SV,SX,SY," +
        "SZ,TC,TD,TF,TG,TH,TJ,TK,TL,TM,TN,TO,TR,TT,TV,TW,TZ,UA,UG,UM,US,UY,UZ,VA,VC,VE,VG,VI,VN,VU,WF,WS,XK,YE,YT," +
        "ZA,ZM,ZW";

    private static readonly Dictionary<string, int> IndexByCode = BuildIndex();
    private static readonly Dictionary<string, IImage> Images = new(StringComparer.Ordinal);
    private static readonly Lazy<Bitmap?> Sprite = new(LoadSprite);

    public static IImage? GetImage(string? countryCode)
    {
        if (GetCell(countryCode) is not { } cell || Sprite.Value is not { } sprite)
        {
            return null;
        }

        var key = countryCode!.ToUpperInvariant();
        lock (Images)
        {
            if (!Images.TryGetValue(key, out var image))
            {
                image = new CroppedBitmap(sprite, cell);
                Images[key] = image;
            }

            return image;
        }
    }

    public static PixelRect? GetCell(string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(countryCode) ||
            !IndexByCode.TryGetValue(countryCode.ToUpperInvariant(), out var index))
        {
            return null;
        }

        return new PixelRect((index % Columns) * CellWidth, (index / Columns) * CellHeight, CellWidth, CellHeight);
    }

    private static Dictionary<string, int> BuildIndex()
    {
        var codes = Codes.Split(',');
        var index = new Dictionary<string, int>(codes.Length, StringComparer.Ordinal);
        for (var position = 0; position < codes.Length; position++)
        {
            index[codes[position]] = position;
        }

        return index;
    }

    private static Bitmap? LoadSprite()
    {
        try
        {
            using var stream = AssetLoader.Open(
                new Uri("avares://SkyCD.Plugin.Feature.Locations/Assets/flags.png"));
            return new Bitmap(stream);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
