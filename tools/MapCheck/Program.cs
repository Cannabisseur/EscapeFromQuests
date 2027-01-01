using System.Text;
using MapCheck;
using TarkovApp.Data;

Console.OutputEncoding = Encoding.UTF8;
var settings = Settings.Parse(args);
if (settings is null)
{
    Console.Error.WriteLine(Settings.Usage);
    return 2;
}

TarkovData? data;
try
{
    data = await LoadAsync(settings);
}
catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

if (data is null)
{
    Console.Error.WriteLine($"No data in {settings.From ?? settings.DataFolder}. Run with --refresh.");
    return 1;
}

var quests = data.Quests.All
    .Where(q => settings.Quests.Count == 0 || settings.Quests.Any(w => w == q.Id || string.Equals(w, q.Name, StringComparison.OrdinalIgnoreCase)))
    .Select(q => q.Id)
    .ToList();
var names = settings.Maps is ["all"] ? data.Maps.All.Select(m => m.Map).ToList() : settings.Maps;
Directory.CreateDirectory(settings.OutFolder);
using var images = new ImageCache(settings.ImageFolder);
var failed = false;
foreach (var name in names)
{
    var detail = data.Pins.Detail(name, quests);
    if (detail is null)
    {
        Console.Error.WriteLine($"Unknown map: {name}. Maps: {string.Join(", ", data.Maps.All.Select(m => m.Map))}");
        failed = true;
        continue;
    }

    if (settings.Floor is not null && detail.Projection.Kind != "none" && detail.Floors.All(f => f.Id != settings.Floor))
    {
        Console.Error.WriteLine($"{detail.Map} has no floor {settings.Floor}. Floors: {string.Join(", ", detail.Floors.Select(f => f.Id))}");
        failed = true;
        continue;
    }

    var path = await new Renderer(settings, images, detail).RenderAsync();
    Console.WriteLine(path);
}

Console.WriteLine($"{images.Downloaded} images downloaded, {images.Missing} not available.");
return failed ? 1 : 0;

static async Task<TarkovData?> LoadAsync(Settings settings)
{
    if (settings.From is { } from)
    {
        var mode = settings.Mode.ApiName();
        string Need(string name) =>
            File.Exists(Path.Combine(from, $"{name}_{mode}.json"))
                ? Path.Combine(from, $"{name}_{mode}.json")
                : Path.Combine(from, name + ".json");
        string? Maybe(string name) => File.Exists(Need(name)) ? Need(name) : null;
        return await TarkovData.LoadFilesAsync(settings.Mode, new PayloadFiles(
            Need("tasks"), Need("tasks_en"), Need("maps"), Need("maps_en"), Need("mapcfg"),
            Maybe("items"), Maybe("items_en"), Maybe("traders"), Maybe("traders_en"), Maybe("hideout"), Maybe("hideout_en")));
    }

    var client = new TarkovDataClient(settings.DataFolder);
    if (settings.Refresh)
    {
        var report = await client.RefreshAsync(settings.Mode);
        foreach (var endpoint in report.Endpoints)
        {
            Console.WriteLine($"  {endpoint.Name,-11} {endpoint.Status} {endpoint.Message}");
        }
    }

    return client.TryLoad(settings.Mode);
}
