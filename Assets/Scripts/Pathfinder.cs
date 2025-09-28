using System;
using System.Collections.Generic;
using UnityEngine;

// Breadth-First Search pathfinder for uniform-cost 4-neighbour grids
// Suitable for this demo: all edge costs are 1 and connectivity is orthogonal.
public static class Pathfinder
{
    // Find shortest path from start to goal over tiles where canEnter(index) is true.
    // Goal tile is always allowed as the final node even if canEnter(goal) is false.
    // Returns true if path found; path includes start and goal indices.
    public static bool FindPath(GridMap map, int start, int goal, Func<int, bool> canEnter, List<int> pathOut)
    {
        pathOut.Clear();
        if (start == goal)
        {
            pathOut.Add(start);
            return true;
        }

        int size = map.Size;
        if (size <= 0) return false;

        var visited = new bool[size];
        var cameFrom = new int[size];
        for (int i = 0; i < size; i++) cameFrom[i] = -1;

        var q = new Queue<int>(size);
        visited[start] = true;
        q.Enqueue(start);

        int w = map.Width;
        int h = map.Height;

        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            if (cur == goal)
            {
                ReconstructPath(cameFrom, goal, pathOut);
                return true;
            }

            int cx = cur % w;
            int cy = cur / w;

            // 4 neighbours (N,S,E,W)
            TryEnqueue(cx + 1, cy);
            TryEnqueue(cx - 1, cy);
            TryEnqueue(cx, cy + 1);
            TryEnqueue(cx, cy - 1);

            void TryEnqueue(int nx, int ny)
            {
                if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) return;
                int ni = ny * w + nx;
                if (visited[ni]) return;
                if (ni != goal && !canEnter(ni)) return;
                visited[ni] = true;
                cameFrom[ni] = cur;
                q.Enqueue(ni);
            }
        }

        return false;
    }

    // Returns distance in steps of the shortest path, or int.MaxValue if unreachable.
    public static int GetPathLength(GridMap map, int start, int goal, Func<int, bool> canEnter)
    {
        if (start == goal) return 0;
        int size = map.Size;
        if (size <= 0) return int.MaxValue;

        var visited = new bool[size];
        var dist = new int[size];
        for (int i = 0; i < size; i++) dist[i] = int.MaxValue;

        var q = new Queue<int>(size);
        visited[start] = true;
        dist[start] = 0;
        q.Enqueue(start);

        int w = map.Width;
        int h = map.Height;

        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            int d = dist[cur] + 1;

            int cx = cur % w;
            int cy = cur / w;

            if (TryVisit(cx + 1, cy, d)) return d;
            if (TryVisit(cx - 1, cy, d)) return d;
            if (TryVisit(cx, cy + 1, d)) return d;
            if (TryVisit(cx, cy - 1, d)) return d;
        }

        // If we get here, either goal is unreachable or not visited
        return dist[goal];

        bool TryVisit(int nx, int ny, int newDist)
        {
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) return false;
            int ni = ny * w + nx;
            if (visited[ni]) return false;
            if (ni != goal && !canEnter(ni)) return false;
            visited[ni] = true;
            dist[ni] = newDist;
            if (ni == goal) return true;
            q.Enqueue(ni);
            return false;
        }
    }

    static void ReconstructPath(int[] cameFrom, int goal, List<int> pathOut)
    {
        int cur = goal;
        while (cur != -1)
        {
            pathOut.Add(cur);
            cur = cameFrom[cur];
        }
        pathOut.Reverse();
    }
}
