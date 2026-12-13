using System.Net.Http.Json;
using System.Text.Json;
using Hateoas.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hateoas.Tests;

/// <summary>A child's links can read the resource it is listed in, so a line is removable only while its cart is open.</summary>
public sealed class ParentResourceTests : IAsyncLifetime
{
    private WebApplication? _app;
    private HttpClient? _client;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient Client => _client ?? throw new InvalidOperationException("Not started.");

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Logging.ClearProviders();
        _ = builder.Services.AddRouting();
        _ = builder.Services.AddHateoas(options => options.CurieName = "oc").AddLinkProvider<LineLinks>();

        var app = builder.Build();
        var api = app.MapGroup(string.Empty).WithHateoas();

        _ = api.MapGet("/carts/{id:int}", (int id) => Results.Json(new Envelope<Cart>(new Cart(id, id == 1 ? "Open" : "Closed", [new Line(10), new Line(11)]))));
        _ = api.MapGet("/lines/{id:int}", (int id) => Results.Json(new Envelope<Line>(new Line(id))));
        _ = api.MapDelete("/carts/{cartId:int}/lines/{id:int}", (int cartId, int id) => Results.NoContent()).WithName("RemoveLine");

        await app.StartAsync();
        _app = app;
        var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_child_link_uses_the_parent_it_is_listed_in()
    {
        var lines = (await Client.GetFromJsonAsync<JsonElement>("/carts/1", Token)).GetProperty("data").GetProperty("lines");

        Assert.Equal($"{Client.BaseAddress}carts/1/lines/11", lines[1].GetProperty("_links").GetProperty("oc:remove").GetProperty("href").GetString());
    }

    [Fact]
    public async Task The_parent_state_can_withhold_a_child_link()
    {
        var lines = (await Client.GetFromJsonAsync<JsonElement>("/carts/2", Token)).GetProperty("data").GetProperty("lines");

        Assert.All(lines.EnumerateArray(), line => Assert.False(line.TryGetProperty("_links", out _)));
    }

    [Fact]
    public async Task A_child_outside_any_parent_has_none()
    {
        var line = (await Client.GetFromJsonAsync<JsonElement>("/lines/10", Token)).GetProperty("data");

        Assert.False(line.TryGetProperty("_links", out _));
    }

    public sealed record Envelope<T>(T Data);

    public sealed record Cart(int Id, string Status, List<Line> Lines);

    public sealed record Line(int Id);

    private sealed class LineLinks : LinkProvider<Line>
    {
        protected override void AddLinks(Line resource, HateoasLinkBuilder links)
        {
            if (links.Parent<Cart>() is { Status: "Open" } cart)
            {
                _ = links.AddCustom("remove", "RemoveLine", HttpMethods.Delete, new { cartId = cart.Id, id = resource.Id });
            }
        }
    }
}
