namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Filesystem;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

/// <summary>
/// Read-only directory listing below one configured root (ADR 0015): the
/// Blazor UI uses it as a directory picker for LocalGit repository
/// locations. Absolute paths and path traversal outside the root are
/// rejected; the endpoint never writes and never follows links outside the
/// root.
/// </summary>
[ApiController]
[Route("api/filesystem")]
[Produces("application/json")]
public sealed class FilesystemController(IOptions<FilesystemOptions> options) : ControllerBase
{
    /// <summary>Lists the subdirectories of <paramref name="path"/> (relative to the configured root, empty for the root).</summary>
    [HttpGet("directories")]
    [ProducesResponseType(typeof(DirectoryListingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult ListDirectories([FromQuery] string? path)
    {
        var root = options.Value.Root;
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
        {
            return this.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                detail: "The filesystem root is not configured.");
        }

        var raw = path ?? string.Empty;
        if (Path.IsPathRooted(raw))
        {
            return this.BadRequest(new ValidationProblemDto(
                ["The path must be relative to the configured root."]));
        }

        var relative = raw.Trim().Replace('\\', '/').Trim('/');

        if (Path.IsPathRooted(relative)
            || relative.Split('/', StringSplitOptions.RemoveEmptyEntries).Contains(".."))
        {
            return this.BadRequest(new ValidationProblemDto(
                ["The path must be relative to the configured root and must not contain '..' segments."]));
        }

        var rootFull = Path.GetFullPath(root);
        var full = relative.Length == 0
            ? rootFull
            : Path.GetFullPath(Path.Combine(rootFull, relative));
        if (full != rootFull && !full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return this.BadRequest(new ValidationProblemDto(
                ["The path resolves outside the configured root."]));
        }

        if (!Directory.Exists(full))
        {
            return this.NotFound();
        }

        var directories = Directory
            .EnumerateDirectories(full)
            .Select(directory => new DirectoryInfo(directory))
            // Symlinks that resolve outside the root are skipped (read-only
            // allow-list, ADR 0015): the listing never exposes the host
            // beyond the configured root.
            .Where(directory =>
            {
                var link = directory.LinkTarget is null
                    ? null
                    : directory.ResolveLinkTarget(returnFinalTarget: true);
                if (link is null)
                {
                    return true;
                }

                var targetFull = Path.GetFullPath(link.FullName);
                return targetFull.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal);
            })
            .Select(directory =>
            {
                var name = directory.Name;
                var relativePath = relative.Length == 0 ? name : $"{relative}/{name}";
                return new DirectoryEntryDto(name, relativePath);
            })
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return this.Ok(new DirectoryListingDto(relative, directories));
    }
}
