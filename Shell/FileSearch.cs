using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Machitan.Start;

namespace Machitan.Shell;

/// <summary>
/// "files:" search in the Start menu: file names in the user's own folders (Desktop,
/// Documents, Downloads, Pictures, Music, Videos), a few levels deep. No index, no web.
/// Runs on a worker thread and stops at a result or time limit.
/// </summary>
internal static class FileSearch
{
    private const int MaxDepth = 5;
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(3);

    internal static List<string> Find(string query, int maxResults, CancellationToken cancel)
    {
        return Find(query, maxResults, cancel, out _);
    }

    /// <summary>
    /// As <see cref="Find(string, int, CancellationToken)"/>, also saying through
    /// <paramref name="timedOut"/> whether the search stopped early (its time limit, or
    /// more matches than the cap kept). Matches are ranked like apps (SearchRank) and
    /// only the best <paramref name="maxResults"/> are kept, so an exact name deep in
    /// the tree beats a substring found first.
    /// </summary>
    internal static List<string> Find(string query, int maxResults, CancellationToken cancel, out bool timedOut)
    {
        timedOut = false;
        var ranked = new List<(int Rank, string File)>(maxResults);
        if (query.Length < 2)
        {
            return new List<string>();
        }

        SearchRank.Query rankQuery = SearchRank.Prepare(query);

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MaxRecursionDepth = MaxDepth,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            ReturnSpecialDirectories = false,
        };

        var timer = Stopwatch.StartNew();
        foreach (string root in Roots())
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*", options))
                {
                    if (cancel.IsCancellationRequested)
                    {
                        return Best(ranked);
                    }

                    if (timer.Elapsed > TimeLimit)
                    {
                        timedOut = true;
                        return Best(ranked);
                    }

                    int rank = SearchRank.Of(Path.GetFileName(file), in rankQuery);
                    if (rank != SearchRank.NoMatch)
                    {
                        if (ranked.Count < maxResults)
                        {
                            ranked.Add((rank, file));
                        }
                        else
                        {
                            // Full: keep this one only over the worst kept so far, and
                            // say results were cut either way.
                            timedOut = true;
                            int worst = 0;
                            for (int i = 1; i < ranked.Count; i++)
                            {
                                if (ranked[i].Rank > ranked[worst].Rank)
                                {
                                    worst = i;
                                }
                            }

                            if (rank < ranked[worst].Rank)
                            {
                                ranked[worst] = (rank, file);
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // An unreadable folder is skipped.
            }
        }

        return Best(ranked);
    }

    /// <summary>The kept matches, best first; equal ranks by name, so the order is steady.</summary>
    private static List<string> Best(List<(int Rank, string File)> ranked)
    {
        ranked.Sort((a, b) => a.Rank != b.Rank
            ? a.Rank.CompareTo(b.Rank)
            : string.Compare(Path.GetFileName(a.File), Path.GetFileName(b.File), StringComparison.OrdinalIgnoreCase));
        var files = new List<string>(ranked.Count);
        foreach ((int _, string file) in ranked)
        {
            files.Add(file);
        }

        return files;
    }

    private static IEnumerable<string> Roots()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root) && seen.Add(root))
            {
                yield return root;
            }
        }
    }
}
