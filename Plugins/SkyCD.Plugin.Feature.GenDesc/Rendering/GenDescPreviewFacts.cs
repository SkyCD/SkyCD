using SkyCD.SDK.Capabilities.Properties;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SkyCD.Plugin.Feature.GenDesc.Models;

namespace SkyCD.Plugin.Feature.GenDesc.Rendering;

/// <summary>
/// Representative stored media properties for the template editor's preview. The keys mirror what a scan
/// and the user store on a catalog entry, so the preview shows exactly what a generation pass can read.
/// </summary>
internal static class GenDescPreviewFacts
{
    internal static Dictionary<string, string> Create(string? category)
    {
        var categoryKey = string.IsNullOrWhiteSpace(category)
            ? TemplateInfo.GeneralCategory
            : category.Trim().ToLowerInvariant();
        var sample = ForCategory(categoryKey);
        var extension = Path.GetExtension(sample.FileName);
        var mimeType = GenDescCategory.MimeFromExtension(extension);
        var facts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Name"] = sample.FileName,
            ["Title"] = sample.Title,
            ["Size"] = sample.SizeBytes.ToString(CultureInfo.InvariantCulture),
            [KnownPropertyKeys.FullName] = Path.Combine("C:", "Media", sample.FileName),
            [KnownPropertyKeys.LastWriteTime] = new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc)
                .ToString("O", CultureInfo.InvariantCulture),

            ["mimetype"] = mimeType,
            ["Category"] = categoryKey,
            ["CategoryTitle"] = GenDescCategory.TitleFor(categoryKey)
        };

        foreach (var (key, value) in sample.Fields)
        {
            facts[key] = value;
        }

        return facts;
    }

    private static Sample ForCategory(string category) => category switch
    {
        "audiobook" => new("Example.Audiobook.m4b", "Example Audiobook", 336_000_000,
        [
            ("Author", "Iris Vale"), ("Narrator", "Rowan Reed"), ("Publisher", "Northwind Audio"),
            ("Year", "2024"), ("Genre", "Fiction|Adventure"), ("Runtime", "7h 46m"),
            ("Bitrate", "96 kbps"), ("Format", "AAC"), ("Plot", "A cartographer follows an unfinished map.")
        ]),
        "comic" => new("Example.Comic.cbz", "Example Comic", 29_000_000,
        [
            ("Series", "City Stories"), ("Issue", "3"), ("Author", "Iris Vale"), ("Artist", "Morgan Lane"),
            ("Year", "2024"), ("Genre", "Adventure"), ("Publisher", "Example Comics"), ("Pages", "32"),
            ("Format", "CBZ")
        ]),
        "course" => new("Example.Course.mp4", "Example Course", 860_000_000,
        [
            ("Instructor", "Morgan Lane"), ("Year", "2024"), ("Duration", "42m"), ("Lessons", "1 of 6"),
            ("Topic", "Photography|Lighting"), ("Language", "English"), ("Format", "MP4"),
            ("Plot", "An introductory lesson on working with natural light.")
        ]),
        "ebook" => new("Example.Ebook.epub", "Example E-book", 2_500_000,
        [
            ("Author", "Iris Vale"), ("Year", "2024"), ("Genre", "Fiction|Adventure"),
            ("Publisher", "Northwind Press"), ("Language", "English"), ("Pages", "280"),
            ("Format", "EPUB"), ("Plot", "A cartographer follows an unfinished map.")
        ]),
        "font" => new("Example.Font.otf", "Example Font", 160_000,
        [
            ("Designer", "Morgan Lane"), ("Foundry", "Example Foundry"), ("Year", "2024"),
            ("Version", "1.2"), ("Format", "OpenType"), ("Language", "English|Lithuanian"), ("License", "OFL")
        ]),
        "game" => new("Example.Game.iso", "Example Game", 1_800_000_000,
        [
            ("Platform", "PC"), ("Year", "2024"), ("Genre", "Adventure|Puzzle"),
            ("Developer", "Example Studio"), ("Publisher", "Example Games"), ("Version", "1.0"),
            ("Language", "English"), ("Rating", "E"), ("Plot", "Explore a quiet island and solve its puzzles.")
        ]),
        "image" => new("Example.Image.png", "Example Image", 5_800_000,
        [
            ("Resolution", "3840 x 2160"), ("Format", "PNG"), ("ColorDepth", "24-bit"),
            ("Author", "Morgan Lane"), ("Year", "2024"), ("Tags", "Landscape|Sunset")
        ]),
        "movie" => new("Example.Movie.2024.1080p.BluRay.x264-GROUP.mkv", "Example Movie", 9_126_805_504,
        [
            ("Year", "2024"), ("Genre", "Action|Drama"), ("Runtime", "1h 58m"), ("Director", "Jane Director"),
            ("Cast", "Actor One|Actor Two"), ("Country", "Canada"), ("Language", "English"), ("Rating", "7.8/10"),
            ("Plot", "A short sample plot used to preview the template layout.")
        ]),
        "music" => new("Example.Track.flac", "Example Track", 30_000_000,
        [
            ("Artist", "Example Artist"), ("Album", "Example Album"), ("Year", "2024"),
            ("Genre", "Jazz"), ("Track", "03"), ("Bitrate", "944 kbps"), ("Format", "FLAC"),
            ("Label", "Example Records"), ("Duration", "4m 14s")
        ]),
        "rom" => new("Example.ROM.nes", "Example ROM", 262_144,
        [
            ("Platform", "NES"), ("Year", "1990"), ("Region", "North America"), ("Genre", "Platformer"),
            ("Developer", "Example Studio"), ("Publisher", "Example Cartridge Co."), ("Version", "1.0"),
            ("Language", "English")
        ]),
        "software" => new("Example.Software.msi", "Example Software", 46_000_000,
        [
            ("Version", "2.4"), ("Platform", "Windows"), ("Developer", "Example Studio"),
            ("Publisher", "Example Software Co."), ("Year", "2024"), ("License", "MIT"),
            ("Requirements", "Windows 11; 4 GB RAM"), ("Plot", "A utility for organizing local files.")
        ]),
        "tv" => new("Example.Show.S01E02.mkv", "Example Show", 1_900_000_000,
        [
            ("Season", "01"), ("Episode", "02"), ("EpisodeTitle", "A New Start"), ("Year", "2024"),
            ("Genre", "Drama"), ("Network", "Example Network"), ("Director", "Jane Director"),
            ("Cast", "Actor One|Actor Two"), ("Rating", "7.8/10"),
            ("Plot", "The team gets an unexpected chance to start over.")
        ]),
        _ => new("Example.File.dat", "Example File", 16_000,
        [
            ("Year", "2024"), ("Format", "Data file"), ("Author", "Morgan Lane"),
            ("Plot", "A sample file for a general-purpose template.")
        ])
    };

    private sealed record Sample(string FileName, string Title, long SizeBytes, (string Key, string Value)[] Fields);
}
