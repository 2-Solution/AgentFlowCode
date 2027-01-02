namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Devices;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Things that are there although nothing is set up with them (ADR 0070). The server asks
/// whether they answer, so only administrators say where.
/// </summary>
[ApiController]
[Route("api/devices")]
[Produces("application/json")]
public sealed class DevicesController(IDeviceStore devices, IStageTypeStore stages) : ControllerBase
{
    private const int Most = 200;

    [HttpGet]
    public async Task<IReadOnlyList<DeviceDto>> List(CancellationToken cancellationToken)
    {
        var marks = await devices.ListMarksAsync(cancellationToken);
        return [.. (await devices.ListAsync(cancellationToken)).Select(d => marks.GetValueOrDefault($"device:{d.Id}") is var mark
            ? new DeviceDto(d.Id, d.Name, d.Kind.ToString(), d.Address, d.Access, d.ConnectedWith, d.SavedBy, mark?.LastReached, mark?.MissingSince) : null!)];
    }

    [HttpPost]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public Task<IActionResult> Add([FromBody] SaveDeviceRequest request, CancellationToken cancellationToken) => this.SaveAsync(new Device(), true, request, cancellationToken);

    [HttpPut("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Change(Guid id, [FromBody] SaveDeviceRequest request, CancellationToken cancellationToken) =>
        (await devices.ListAsync(cancellationToken)).FirstOrDefault(d => d.Id == id) is { } device ? await this.SaveAsync(device, false, request, cancellationToken) : this.NotFound();

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        (await stages.ListStagesAsync(cancellationToken)).Where(s => s.DeviceId == id).Select(s => s.Name).ToList() is { Count: > 0 } used
            ? this.Conflict(new ValidationProblemDto([$"These stages are on it: {string.Join(", ", used)}. Choose another place for them first."]))
            : await devices.DeleteAsync(id, cancellationToken) ? this.NoContent() : this.NotFound();

    private async Task<IActionResult> SaveAsync(Device device, bool isNew, SaveDeviceRequest request, CancellationToken cancellationToken)
    {
        static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var all = await devices.ListAsync(cancellationToken);
        var (name, address, access) = (Trimmed(request.Name) ?? string.Empty, Trimmed(request.Address), Trimmed(request.Access));
        var others = (request.ConnectedWith ?? []).Distinct().ToList();
        List<string> errors = [];
        if (name.Length is 0 or > 100 || name.Any(char.IsControl))
        {
            errors.Add("Give it a name with at most 100 characters.");
        }
        else if (all.Any(d => d.Id != device.Id && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add($"There is '{name}' already.");
        }

        if (isNew && all.Count >= Most)
        {
            errors.Add($"At most {Most} devices.");
        }

        if (!Enum.TryParse<DeviceKind>(request.Kind, true, out var kind) || !Enum.IsDefined(kind))
        {
            errors.Add($"Kind is one of: {string.Join(", ", Enum.GetNames<DeviceKind>())}.");
        }

        if (address is not null && (address.Length > 500 || DeviceAddress.Read(address) is null))
        {
            errors.Add("The address is a URL such as https://build.example.org, or a host with a port such as 192.168.1.20:22. Never with a password.");
        }

        if (access?.Length > 500)
        {
            errors.Add("Say in at most 500 characters how to get to it.");
        }
        else if (access is not null && Assistant.SecretText.IsIn(access))
        {
            errors.Add(Assistant.SecretText.Refusal);
        }

        if (others.Any(o => o == device.Id || all.All(d => d.Id != o)))
        {
            errors.Add("It can only be connected with other devices of the list.");
        }

        if (!isNew && (address is null || !address.StartsWith("http", StringComparison.OrdinalIgnoreCase)) && (await stages.ListStagesAsync(cancellationToken)).Any(s => s.DeviceId == device.Id))
        {
            errors.Add("Stages are on it, so it needs a URL.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        (device.Name, device.Kind, device.Address, device.Access, device.ConnectedWith, device.SavedBy) = (name, kind, address, access, others, this.User.Identity?.Name);
        await devices.SaveAsync(device, cancellationToken);
        return this.Ok(new DeviceDto(device.Id, device.Name, device.Kind.ToString(), device.Address, device.Access, device.ConnectedWith, device.SavedBy, null, null));
    }
}
