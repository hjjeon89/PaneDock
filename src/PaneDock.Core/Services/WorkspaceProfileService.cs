using PaneDock.Core.Models;

namespace PaneDock.Core.Services;

/// <summary>
/// Normalizes, deduplicates, updates, and deletes named workspace profiles
/// stored inside workspace.json.
/// </summary>
public static class WorkspaceProfileService
{
    public const int MaxProfiles = 12;
    private const int MaxNameLength = 40;

    public static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var parts = name.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;

        var collapsed = string.Join(' ', parts);
        return collapsed.Length > MaxNameLength ? collapsed[..MaxNameLength] : collapsed;
    }

    public static IReadOnlyList<WorkspaceProfile> NormalizeList(
        IEnumerable<WorkspaceProfile>? profiles,
        Func<WorkspaceProfile, WorkspaceProfile> normalizeProfile)
    {
        ArgumentNullException.ThrowIfNull(normalizeProfile);
        if (profiles is null)
            return [];

        var result = new List<WorkspaceProfile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in profiles)
        {
            if (candidate is null)
                continue;

            var name = NormalizeName(candidate.Name);
            if (name is null || !seen.Add(name))
                continue;

            var normalized = normalizeProfile(candidate);
            normalized.Name = name;
            result.Add(normalized);
            if (result.Count >= MaxProfiles)
                break;
        }
        return result;
    }

    public static IReadOnlyList<WorkspaceProfile> SaveOrUpdate(
        IReadOnlyList<WorkspaceProfile> profiles,
        WorkspaceProfile profile,
        out bool saved)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(profile);

        var name = NormalizeName(profile.Name);
        if (name is null)
        {
            saved = false;
            return profiles;
        }

        profile.Name = name;
        var list = profiles.ToList();
        var existing = list.FindIndex(item =>
            string.Equals(NormalizeName(item.Name), name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            list[existing] = profile;
            saved = true;
            return list;
        }

        if (list.Count >= MaxProfiles)
        {
            saved = false;
            return list;
        }

        list.Add(profile);
        saved = true;
        return list;
    }

    public static IReadOnlyList<WorkspaceProfile> Delete(
        IReadOnlyList<WorkspaceProfile> profiles,
        string? name)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var normalized = NormalizeName(name);
        if (normalized is null)
            return profiles;

        return profiles
            .Where(item => !string.Equals(NormalizeName(item.Name), normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
