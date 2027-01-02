namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using AgentFlowCode.Api;
using AgentFlowCode.Api.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>Devices people wrote down, and whether they answer (ADR 0070).</summary>
public sealed class DeviceTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient person;

    public DeviceTests() => this.person = this.factory.CreateClient();

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task ADevice_IsAskedNowAndThen_AndAStageOnItMovesWithIt()
    {
        await this.person.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Garden", "", null, null), this.token);
        var project = (await this.person.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", this.token))!.Single().Id;
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        var port = ((IPEndPoint)door.LocalEndpoint).Port;
        var device = (await (await this.person.PostAsJsonAsync("/api/devices", new SaveDeviceRequest("Nook", "Server", $"http://127.0.0.1:{port}", "ssh from the office", null), this.token)).Content.ReadFromJsonAsync<DeviceDto>(this.token))!;
        var stage = new StageDto(Guid.Empty, "Test", 1, "Test", "Address", null, null, null, null, "/shop", "/shop/health", null, false, [], false, DeviceId: device.Id);
        (await (await this.person.PostAsJsonAsync($"/api/projects/{project}/stages", stage, this.token)).Content.ReadFromJsonAsync<StageDto>(this.token))!.Address.ShouldBe($"http://127.0.0.1:{port}/shop");
        (await this.person.DeleteAsync($"/api/devices/{device.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await this.factory.Services.GetRequiredService<ReachClock>().LookAsync(this.token);
        (await this.DevicesAsync()).Single().LastReached.ShouldNotBeNull();
        door.Stop();
        await this.factory.Services.GetRequiredService<ReachClock>().LookAsync(this.token);
        (await this.DevicesAsync()).Single().MissingSince.ShouldNotBeNull();

        (await this.person.PutAsJsonAsync($"/api/devices/{device.Id}", new SaveDeviceRequest("Nook", "Server", "https://nook.example.org", null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var moved = (await this.person.GetFromJsonAsync<StagesResponse>($"/api/projects/{project}/stages", this.token))!.Stages.Single();
        (moved.Address, moved.HealthAddress).ShouldBe(("https://nook.example.org/shop", "https://nook.example.org/shop/health"));
        (await this.person.PutAsJsonAsync($"/api/devices/{device.Id}", new SaveDeviceRequest("Nook", "Server", null, null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<List<DeviceDto>> DevicesAsync() => (await this.person.GetFromJsonAsync<List<DeviceDto>>("/api/devices", this.token))!;
}
