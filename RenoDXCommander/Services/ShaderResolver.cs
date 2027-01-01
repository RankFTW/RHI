namespace RenoDXCommander.Services;

/// <summary>
/// Resolves a minimal set of shader packs that cover the .fx files required by a ReShade preset,
/// avoiding redundant overlapping packs (which would deploy duplicate .fx files and double-apply effects).
/// </summary>
public static class ShaderResolver
{
    /// <summary>
    /// Given a set of required .fx filenames and a dictionary mapping pack IDs
    /// to their file lists, returns a minimal set of pack IDs that cover every
    /// resolvable required .fx file, plus the set of unresolved .fx files not found in any pack.
    /// Case-insensitive matching on .fx filenames.
    /// </summary>
    public static (HashSet<string> MatchedPackIds, HashSet<string> UnresolvedFiles) Resolve(
        IEnumerable<string> requiredFxFiles,
        IReadOnlyDictionary<string, IReadOnlyList<string>> packFileLists)
    {
        var matchedPackIds = new HashSet<string>(StringComparer.Ordinal);
        var unresolvedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (requiredFxFiles is null || packFileLists is null)
            return (matchedPackIds, unresolvedFiles);

        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fxFile in requiredFxFiles)
        {
            if (!string.IsNullOrWhiteSpace(fxFile))
                required.Add(fxFile.Trim());
        }
        if (required.Count == 0)
            return (matchedPackIds, unresolvedFiles);

        // Map each pack to the subset of required .fx files it contains, and each required file to its candidate packs.
        var packCovers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var fileToPacks = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var fx in required)
            fileToPacks[fx] = new List<string>();

        foreach (var (packId, fileList) in packFileLists)
        {
            if (fileList is null) continue;
            HashSet<string>? covered = null;
            foreach (var entry in fileList)
            {
                if (entry is null) continue;
                var fileName = Path.GetFileName(entry);
                if (!required.Contains(fileName)) continue;
                covered ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (covered.Add(fileName))
                    fileToPacks[fileName].Add(packId);
            }
            if (covered != null)
                packCovers[packId] = covered;
        }

        var uncovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fx, packs) in fileToPacks)
        {
            if (packs.Count == 0)
                unresolvedFiles.Add(fx);
            else
                uncovered.Add(fx);
        }

        // Phase 1: Any .fx file only available in a single pack makes that pack mandatory.
        // Selecting it also covers any overlapping files it shares with other packs.
        foreach (var (fx, packs) in fileToPacks)
        {
            if (packs.Count != 1) continue;
            var onlyPack = packs[0];
            if (matchedPackIds.Add(onlyPack) && packCovers.TryGetValue(onlyPack, out var covered))
                uncovered.ExceptWith(covered);
        }

        // Phase 2: Greedy minimal set cover for any remaining ambiguous files (present in 2+ packs).
        while (uncovered.Count > 0)
        {
            string? bestPack = null;
            int bestGain = 0;
            int bestPackSize = int.MaxValue;

            foreach (var (packId, covered) in packCovers)
            {
                if (matchedPackIds.Contains(packId)) continue;
                int gain = 0;
                foreach (var fx in covered)
                    if (uncovered.Contains(fx)) gain++;
                if (gain == 0) continue;

                int packSize = packFileLists[packId]?.Count ?? int.MaxValue;
                bool better = gain > bestGain
                    || (gain == bestGain && packSize < bestPackSize)
                    || (gain == bestGain && packSize == bestPackSize
                        && string.Compare(packId, bestPack, StringComparison.OrdinalIgnoreCase) < 0);
                if (better)
                {
                    bestPack = packId;
                    bestGain = gain;
                    bestPackSize = packSize;
                }
            }

            if (bestPack == null) break;
            matchedPackIds.Add(bestPack);
            uncovered.ExceptWith(packCovers[bestPack]);
        }

        return (matchedPackIds, unresolvedFiles);
    }
}
