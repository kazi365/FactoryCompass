using System;
using System.Collections.Generic;

namespace FactoryCompass
{
    internal sealed partial class Layout
    {
        // All shelf builders run synchronously inside one cold search. Never
        // put routing scratch data on a Stock or a retained Pareto front.
        internal static IDisposable BeginRouting() { return new PatchBoard.Session(); }
        // A joined tower panel may negotiate its crossings more aggressively.
        // Never reuse such paths in the caller's regular two-deck cache.
        internal static IDisposable BeginJointRouting(bool overflow,Func<bool> stop) {
            return new PatchBoard.Session(overflow,stop);
        }

        // Every thread keeps its own solved boards. A helper starts a session
        // of the same kind as the one it helps.
        internal static Func<IDisposable> ShareRouting() { return PatchBoard.Session.Share(); }

        sealed partial class PatchBoard
        {
            [ThreadStatic] static Session session;

            internal sealed class Session : IDisposable
            {
                readonly Session previous;
                readonly Dictionary<int, Solution> solutions = new Dictionary<int, Solution>();
                int bytesLeft = 8 * 1024 * 1024;
                internal int Hits { get; private set; }
                internal readonly bool Overflow;
                internal readonly Func<bool> Stop;

                internal Session() { previous = session; session = this; }
                internal Session(bool overflow,Func<bool> stop):this(){Overflow=overflow;Stop=stop;}
                public void Dispose() { session = previous; }
                internal static Func<IDisposable> Share()
                {
                    var own = session;
                    bool overflow = own != null && own.Overflow;
                    var stop = own == null ? null : own.Stop;
                    return () => new Session(overflow, stop);
                }

                internal string Solve(PatchBoard board)
                {
                    if(Stop!=null)return board.RouteAll();
                    // Hashes are a lookup hint only. Every match also checks
                    // dimensions, edge policy, ordered pins and both masks.
                    int key = board.IndexKey();
                    Solution found;
                    if (solutions.TryGetValue(key, out found) && found.Matches(board))
                    {
                        Hits++;
                        return found.CopyTo(board);
                    }

                    string problem = board.RouteAll();
                    int size = board.fixedCell.Length + 128 + board.links.Count * 48;
                    if (problem == null)
                        foreach (var gap in board.links) size += 4 * gap.Cells.Count;
                    if (size <= bytesLeft && solutions.Count < 1536)
                    {
                        solutions[key] = new Solution(board, problem);
                        bytesLeft -= size;
                    }
                    return problem;
                }
            }

            int IndexKey()
            {
                unchecked
                {
                    int key = (width * 397 + height) * 2 + (west ? 1 : 0);
                    foreach (var gap in links)
                    {
                        key = key * 397 + gap.Source;
                        key = key * 397 + (gap.Reverse ? ~gap.Target : gap.Target);
                    }
                    return key;
                }
            }

            sealed class Solution
            {
                readonly int width, height;
                readonly bool west, hug;
                readonly bool[] mask;
                readonly int[] pins;
                readonly int[][] paths;
                readonly string error;

                internal Solution(PatchBoard board, string problem)
                {
                    width = board.width; height = board.height; west = board.west; hug = board.Hug;
                    mask = (bool[])board.fixedCell.Clone();
                    error = problem;
                    pins = new int[board.links.Count * 3];
                    if (error == null) paths = new int[board.links.Count][];
                    for (int i = 0; i < board.links.Count; i++)
                    {
                        var gap = board.links[i];
                        pins[i*3] = gap.Source;
                        pins[i*3+1] = gap.Target;
                        pins[i*3+2] = gap.Reverse ? 1 : 0;
                        if (paths != null) paths[i] = gap.Cells.ToArray();
                    }
                }

                internal bool Matches(PatchBoard board)
                {
                    if (width != board.width || height != board.height || west != board.west || hug != board.Hug ||
                        pins.Length != 3 * board.links.Count) return false;
                    for (int i = 0; i < board.links.Count; i++)
                    {
                        var gap = board.links[i];
                        if (gap.Source != pins[i*3] || gap.Target != pins[i*3+1] ||
                            gap.Reverse != (pins[i*3+2] != 0)) return false;
                    }
                    for (int i = 0; i < mask.Length; i++)
                        if (mask[i] != board.fixedCell[i]) return false;
                    return true;
                }

                internal string CopyTo(PatchBoard board)
                {
                    // Only the gap cells are consumed by EmitRun. The rest of
                    // the graph and its inventory are built anew for this trial.
                    if (error == null)
                        for (int i = 0; i < paths.Length; i++) board.links[i].Cells.AddRange(paths[i]);
                    return error;
                }
            }

            internal void Connect()
            {
                // Solved boards are known by their pins and free cells, not by the ways
                // they started with or by how long they were tried.
                string error = session == null || Settled || Patient ? RouteAll() : session.Solve(this);
                if (error != null) throw new InvalidOperationException(error);
            }
        }
    }
}
