using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public sealed record ShipCatalogLoadResult(IReadOnlyList<ShipCatalogEntry> Ships, string? Error)
{
    public bool IsAvailable => Ships.Count > 0;
}

/// <summary>
/// Single catalog boundary for all model selectors and comparisons. Fields are read
/// directly from GPT Home's "当前可飞舰船" worksheet; no second model list is used.
/// </summary>
public static class ShipCatalogService
{
    private const string EmbeddedCatalogResource = "StarCitizenFleetManager.Data.ship-catalog.json";
    private static readonly JsonSerializerOptions CatalogOptions = new(JsonSerializerDefaults.Web);
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static Task<ShipCatalogLoadResult> LoadEmbeddedAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedCatalogResource)
                    ?? throw new InvalidDataException("程序内未找到舰船目录资源。");
                var ships = JsonSerializer.Deserialize<ShipCatalogEntry[]>(stream, CatalogOptions);
                cancellationToken.ThrowIfCancellationRequested();
                if (ships is null || ships.Length == 0) return new ShipCatalogLoadResult([], "程序内置舰船目录为空。");
                if (ships.Any(ship => string.IsNullOrWhiteSpace(ship.Id) || string.IsNullOrWhiteSpace(ship.NameEnglish) || string.IsNullOrWhiteSpace(ship.NameChinese)))
                    return new ShipCatalogLoadResult([], "程序内置舰船目录包含缺少稳定标识或中英文名称的记录。");
                if (ships.Select(ship => ship.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != ships.Length)
                    return new ShipCatalogLoadResult([], "程序内置舰船目录包含重复型号标识，已停止型号选择以避免关联错误。");
                return new ShipCatalogLoadResult(ships.OrderBy(ship => ship.NameChinese, StringComparer.CurrentCulture).ThenBy(ship => ship.NameEnglish, StringComparer.OrdinalIgnoreCase).ToArray(), null);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
            {
                return new ShipCatalogLoadResult([], "程序内置舰船目录无法读取：" + ex.Message);
            }
        }, cancellationToken);

    public static Task<ShipCatalogLoadResult> LoadAsync(string workbookPath, CancellationToken cancellationToken = default) =>
        Task.Run(() => Load(workbookPath, cancellationToken), cancellationToken);

    private static ShipCatalogLoadResult Load(string workbookPath, CancellationToken cancellationToken)
    {
        try
        {
            using var archive = ZipFile.OpenRead(workbookPath);
            var workbook = ReadXml(archive, "xl/workbook.xml");
            var relations = ReadXml(archive, "xl/_rels/workbook.xml.rels");
            var sheet = workbook.Root?.Element(Spreadsheet + "sheets")?.Elements(Spreadsheet + "sheet")
                .FirstOrDefault(item => (string?)item.Attribute("name") == "当前可飞舰船");
            if (sheet is null) return new([], "舰船表中找不到“当前可飞舰船”工作表。");
            var relationId = (string?)sheet.Attribute(Relationships + "id");
            var target = relations.Root?.Elements(PackageRelationships + "Relationship")
                .FirstOrDefault(item => (string?)item.Attribute("Id") == relationId)?.Attribute("Target")?.Value;
            if (string.IsNullOrWhiteSpace(target)) return new([], "舰船表工作表链接无效。");
            var worksheetPath = ResolveWorksheetPath(target);
            var worksheet = ReadXml(archive, worksheetPath);
            var sharedStrings = archive.GetEntry("xl/sharedStrings.xml") is { } sharedEntry
                ? ReadSharedStrings(sharedEntry) : [];
            var ships = new List<ShipCatalogEntry>();
            var headersFound = false;
            foreach (var row in worksheet.Descendants(Spreadsheet + "row"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rowNumber = (string?)row.Attribute("r");
                if (rowNumber == "4")
                {
                    var header = ReadRow(row, sharedStrings);
                    headersFound = header.GetValueOrDefault(1) == "英文名（游戏名）" && header.GetValueOrDefault(0) == "中文名（常用译名）";
                    continue;
                }
                if (!int.TryParse(rowNumber, out var number) || number < 5) continue;
                var cells = ReadRow(row, sharedStrings);
                var chinese = cells.GetValueOrDefault(0)?.Trim();
                var english = cells.GetValueOrDefault(1)?.Trim();
                if (string.IsNullOrWhiteSpace(chinese) || string.IsNullOrWhiteSpace(english)) continue;
                ships.Add(new ShipCatalogEntry
                {
                    // The source table has no UUID column. The exact English game name is unique
                    // in this worksheet and gives a stable key across translations and row moves.
                    Id = "gpt-home:" + english.ToUpperInvariant(),
                    NameEnglish = english,
                    NameChinese = chinese,
                    Manufacturer = cells.GetValueOrDefault(2)?.Trim() ?? "",
                    Role = cells.GetValueOrDefault(3)?.Trim() ?? "",
                    Size = cells.GetValueOrDefault(4)?.Trim() ?? "",
                    Dimensions = cells.GetValueOrDefault(5)?.Trim() ?? ""
                });
            }

            if (!headersFound) return new([], "舰船表列名与预期字段不一致，已停止加载。");
            if (ships.Count == 0) return new([], "舰船表中没有可用舰船条目。");
            if (ships.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != ships.Count)
                return new([], "舰船表包含重复英文游戏名，已停止型号选择以避免关联错误。");
            return new(ships.OrderBy(s => s.NameChinese, StringComparer.CurrentCulture).ThenBy(s => s.NameEnglish, StringComparer.OrdinalIgnoreCase).ToArray(), null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException or ArgumentException)
        {
            return new([], "舰船表无法读取：" + ex.Message);
        }
    }

    private static XDocument ReadXml(ZipArchive archive, string path)
    {
        var entry = archive.GetEntry(path) ?? throw new InvalidDataException("舰船表缺少工作表文件：" + path);
        using var stream = entry.Open();
        return XDocument.Load(stream, LoadOptions.None);
    }
    private static string ResolveWorksheetPath(string target)
    {
        var normalized = target.Replace('\\', '/');
        if (normalized.StartsWith('/')) return normalized.TrimStart('/');
        var parts = new List<string> { "xl" };
        foreach (var part in normalized.Split('/'))
        {
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (part.Length > 0 && part != ".") parts.Add(part);
        }
        return string.Join('/', parts);
    }
    private static string[] ReadSharedStrings(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var document = XDocument.Load(stream, LoadOptions.None);
        return document.Root?.Elements(Spreadsheet + "si").Select(item => string.Concat(item.Descendants(Spreadsheet + "t").Select(text => text.Value))).ToArray() ?? [];
    }
    private static Dictionary<int, string> ReadRow(XElement row, string[] sharedStrings)
    {
        var cells = new Dictionary<int, string>();
        foreach (var cell in row.Elements(Spreadsheet + "c"))
        {
            var reference = (string?)cell.Attribute("r") ?? "";
            var column = 0;
            foreach (var character in reference.TakeWhile(char.IsLetter)) column = column * 26 + char.ToUpperInvariant(character) - 'A' + 1;
            if (column == 0) continue;
            var type = (string?)cell.Attribute("t");
            var value = cell.Element(Spreadsheet + "v")?.Value ?? "";
            if (type == "s" && int.TryParse(value, out var sharedIndex) && sharedIndex >= 0 && sharedIndex < sharedStrings.Length) value = sharedStrings[sharedIndex];
            else if (type == "inlineStr") value = string.Concat(cell.Descendants(Spreadsheet + "t").Select(text => text.Value));
            cells[column - 1] = value;
        }
        return cells;
    }
}
