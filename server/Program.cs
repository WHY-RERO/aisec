using System.Text;
using System.Threading.RateLimiting;
using AiSec;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("pair", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});
var app = builder.Build();
app.UseStaticFiles();
app.UseRateLimiter();
app.MapGet("/v1/health", () => Results.Text("aisec-ready-v1", "text/plain"));

var mailbox = new PairingMailbox(TimeProvider.System);
var pair = app.MapGroup("/v1/pair/{room:length(32)}/{slot}").RequireRateLimiting("pair");
pair.MapPut("", async (string room, string slot, HttpRequest request) =>
{
    if (!PairingMailbox.IsRoom(room) || !PairingMailbox.IsSlot(slot)) return Results.NotFound();
    if (request.ContentLength > PairingMailbox.MaxMessage) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    var buffer = new byte[PairingMailbox.MaxMessage + 1];
    var read = 0;
    while (read < buffer.Length)
    {
        var n = await request.Body.ReadAsync(buffer.AsMemory(read));
        if (n == 0) break;
        read += n;
    }
    if (read > PairingMailbox.MaxMessage) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    string message;
    try { message = new UTF8Encoding(false, true).GetString(buffer, 0, read); }
    catch (DecoderFallbackException) { return Results.BadRequest(); }
    return mailbox.Write(room, slot, message) switch
    {
        PairingMailbox.Result.Stored => Results.NoContent(),
        PairingMailbox.Result.Exists => Results.Conflict(),
        PairingMailbox.Result.Full => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        _ => Results.BadRequest(),
    };
});
pair.MapGet("", (string room, string slot, HttpResponse response) =>
{
    response.Headers.CacheControl = "no-store";
    return PairingMailbox.IsRoom(room) && PairingMailbox.IsSlot(slot) && mailbox.Read(room, slot) is { } message
        ? Results.Text(message, "text/plain") : Results.NotFound();
});

var doorbell = new Doorbell(TimeProvider.System);
var bell = app.MapGroup("/v1/bell/{room:length(32)}").RequireRateLimiting("pair");
bell.MapPut("", async (string room, HttpRequest request) =>
{
    if (!PairingMailbox.IsRoom(room)) return Results.NotFound();
    if (request.ContentLength > PairingMailbox.MaxMessage) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    using var reader = new StreamReader(request.Body, new UTF8Encoding(false, true));
    var buffer = new char[PairingMailbox.MaxMessage + 1];
    var read = await reader.ReadBlockAsync(buffer);
    if (read > PairingMailbox.MaxMessage) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    return doorbell.Ring(room, new string(buffer, 0, read)) switch
    {
        Doorbell.Result.Stored => Results.NoContent(),
        Doorbell.Result.Full => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        _ => Results.BadRequest(),
    };
});
bell.MapGet("", (string room, HttpResponse response) =>
{
    response.Headers.CacheControl = "no-store";
    return Results.Text(string.Join("\n", doorbell.Drain(room)), "text/plain");
});
bell.MapGet("/seen", (string room, HttpResponse response) =>
{
    response.Headers.CacheControl = "no-store";
    return doorbell.SinceSeen(room) is { } since ? Results.Text(((long)since.TotalSeconds).ToString(), "text/plain") : Results.NotFound();
});
app.Run();
