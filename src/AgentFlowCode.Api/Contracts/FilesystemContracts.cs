namespace AgentFlowCode.Api.Contracts;

/// <summary>A directory below the configured filesystem root (read-only listing).</summary>
public sealed record DirectoryEntryDto(string Name, string RelativePath);

/// <summary>Listing of the subdirectories of one directory below the root.</summary>
public sealed record DirectoryListingDto(string Path, IReadOnlyList<DirectoryEntryDto> Directories);
