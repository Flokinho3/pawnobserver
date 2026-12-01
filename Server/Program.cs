using Microsoft.Extensions.FileProviders;
using PawnObserverServer;

var builder = WebApplication.CreateBuilder(args);

// Local only: the server is not exposed to the network. PAWNOBSERVER_PORT changes just the port.
string port = Environment.GetEnvironmentVariable("PAWNOBSERVER_PORT") ?? "5058";
builder.WebHost.UseUrls("http://127.0.0.1:" + port);

builder.Services.AddSingleton<SnapshotStore>();
builder.Services.AddHostedService<SaveFolderWatcher>();
builder.Services.AddSingleton<WatchList>();
builder.Services.AddSingleton<OrderQueue>();
// The OBS video (ObsVideo.cs) is not registered: viewers only see their colonist's camera,
// never the player's screen.
var app = builder.Build();

// The web page lives in ../Web, next to the Server folder. In the project it is found from the
// current folder (dotnet run); in the downloaded package, from the folder of the program.
string webRoot = new[] { builder.Environment.ContentRootPath, AppContext.BaseDirectory }
    .Select(folder => Path.GetFullPath(Path.Combine(folder, "..", "Web")))
    .FirstOrDefault(Directory.Exists)
    ?? throw new DirectoryNotFoundException("Pasta Web não encontrada ao lado da pasta do servidor.");
var webFiles = new PhysicalFileProvider(webRoot);
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = webFiles });
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = webFiles,
    // The page changes often: the browser must check for a new version instead of reusing an old one.
    OnPrepareResponse = response => response.Context.Response.Headers.CacheControl = "no-cache",
});

// Latest snapshot for the browser.
app.MapGet("/api/state", (SnapshotStore store) =>
    store.Json is null
        ? Results.NotFound(new { error = "no snapshot yet" })
        : Results.Content(store.Json, "application/json"));

// Terrain grid for the map background. Written by the mod once per map load.
app.MapGet("/api/terrain", () => ServeSaveFile("pawnobserver_terrain.json"));

// Walls, rocks, doors and other buildings. Rewritten by the mod while the game runs.
app.MapGet("/api/structures", () => ServeSaveFile("pawnobserver_structures.json"));

// Status for debugging: where the server reads from and when the last snapshot arrived.
app.MapGet("/api/status", (SnapshotStore store) => Results.Json(new
{
    saveFolder = SaveFolderWatcher.SaveFolder,
    snapshotFile = Path.Combine(SaveFolderWatcher.SaveFolder, "pawnobserver.json"),
    fileExists = File.Exists(Path.Combine(SaveFolderWatcher.SaveFolder, "pawnobserver.json")),
    lastReceivedUtc = store.ReceivedAtUtc,
}));

// Colonist cameras. Each viewer repeats its request; the mod renders every watched colonist in turns.
app.MapPost("/api/view/focus", (HttpRequest request, string id, WatchList watching) =>
{
    if (!IsOwnPage(request))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!WatchList.IsValidId(id))
        return Results.BadRequest(new { error = "invalid id" });
    try
    {
        return watching.Watch(id)
            ? Results.NoContent()
            : Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }
    catch (IOException)
    {
        // The game is reading the file; the viewer repeats the request shortly.
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

// Colonists being watched right now.
app.MapGet("/api/view/watched", (WatchList watching) => Results.Json(watching.Current()));

// Latest picture of one colonist; 404 when the mod has not produced one recently.
app.MapGet("/api/view/image", async (HttpContext context, string id) =>
{
    if (!WatchList.IsValidId(id))
        return Results.BadRequest(new { error = "invalid id" });
    var file = new FileInfo(Path.Combine(SaveFolderWatcher.SaveFolder, $"pawnobserver_view_{id}.jpg"));
    if (!file.Exists || DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromSeconds(3))
        return Results.NotFound(new { error = "no recent picture" });
    try
    {
        // Share everything so the game can replace the file while it is read.
        await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Bytes(memory.ToArray(), "image/jpeg");
    }
    catch (IOException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

// Timings measured by the mod for the latest picture of one colonist.
app.MapGet("/api/view/status", (string id) =>
    WatchList.IsValidId(id)
        ? ServeSaveFile($"pawnobserver_view_{id}.json")
        : Results.BadRequest(new { error = "invalid id" }));

// Work this colonist can be told to do now. Rewritten by the mod while the colonist is watched.
app.MapGet("/api/tasks", (string id) =>
    WatchList.IsValidId(id)
        ? ServeSaveFile($"pawnobserver_tasks_{id}.json")
        : Results.BadRequest(new { error = "invalid id" }));

// A viewer's order. Only for a colonist that is being watched, and only from this server's page.
app.MapPost("/api/order", (HttpRequest request, string id, string task, WatchList watching, OrderQueue orders) =>
{
    if (!IsOwnPage(request))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!WatchList.IsValidId(id) || !OrderQueue.IsValidTask(task))
        return Results.BadRequest(new { error = "invalid order" });
    if (!watching.Current().Contains(id))
        return Results.Conflict(new { error = "colonist is not being watched" });
    try
    {
        string? orderId = orders.Add(id, task);
        return orderId is null
            ? Results.StatusCode(StatusCodes.Status429TooManyRequests)
            : Results.Json(new { order = orderId });
    }
    catch (IOException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

// What happened to the latest order of this colonist.
app.MapGet("/api/order/result", (string id) =>
    WatchList.IsValidId(id)
        ? ServeSaveFile($"pawnobserver_orderresult_{id}.json")
        : Results.BadRequest(new { error = "invalid id" }));

app.Run();

// True for requests from this server's own page (or from tools that send no Origin header).
static bool IsOwnPage(HttpRequest request)
{
    string origin = request.Headers.Origin.ToString();
    return origin.Length == 0 || (Uri.TryCreate(origin, UriKind.Absolute, out Uri? from) && from.IsLoopback);
}

// Returns a JSON file written by the mod: 404 if it does not exist yet, 503 while it is being written.
static IResult ServeSaveFile(string fileName)
{
    string path = Path.Combine(SaveFolderWatcher.SaveFolder, fileName);
    if (!File.Exists(path))
        return Results.NotFound(new { error = "not exported yet" });
    try
    {
        return Results.Text(File.ReadAllText(path), "application/json");
    }
    catch (IOException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}
