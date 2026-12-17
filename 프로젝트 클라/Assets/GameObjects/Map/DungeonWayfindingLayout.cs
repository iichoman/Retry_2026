using System.Collections.Generic;
using UnityEngine;

public static class DungeonWayfindingLayout
{
    private const int MaxLookAhead = 64;
    private const float MinSpacing = 3.25f;
    private const float RepeatSpacing = 8f;
    private const int MaxMarkers = 24;
    private static readonly Vector3Int[] Directions =
    {
        Vector3Int.right, Vector3Int.left, Vector3Int.forward, Vector3Int.back
    };

    public readonly struct Marker
    {
        public readonly Vector3Int Origin, Direction;
        public readonly Room Destination;
        public readonly bool AtCorridorJunction;

        public Marker(Vector3Int origin, Vector3Int direction, Room destination, bool atCorridorJunction)
        {
            Origin = origin;
            Direction = direction;
            Destination = destination;
            AtCorridorJunction = atCorridorJunction;
        }

        public Vector3 Center(DungeonGenerator_ChunkMesh generator) =>
            generator.TileToWorldCenter(Origin) + (Vector3)Direction * (AtCorridorJunction ? 2.5f : 0.5f);
    }

    public static List<Marker> FindMarkers(DungeonGenerator_ChunkMesh generator)
    {
        var paths = new HashSet<Vector3Int>();
        foreach (var corridor in generator.Corridors)
        {
            AddSegment(generator, corridor.start, corridor.corner, paths);
            AddSegment(generator, corridor.corner, corridor.end, paths);
        }

        var roomAt = new Dictionary<Vector3Int, Room>();
        var startTiles = new HashSet<Vector3Int>();
        var startRooms = generator.GetAssignedStartRooms();
        var orderedTiles = new List<Vector3Int>(paths);
        orderedTiles.Sort(CompareTile);
        foreach (var tile in orderedTiles)
        {
            foreach (var room in generator.Rooms)
            {
                if (!room.floorTiles.Contains(tile)) continue;
                roomAt[tile] = room;
                break;
            }
            foreach (var room in startRooms)
            {
                if (tile.x < room.bounds.xMin || tile.x >= room.bounds.xMax ||
                    tile.z < room.bounds.zMin || tile.z >= room.bounds.zMax) continue;
                startTiles.Add(tile);
                break;
            }
        }

        var junctionArms = new List<(Vector3Int origin, Vector3Int direction)>();
        var roomDoors = new Dictionary<Room, List<(Vector3Int origin, Vector3Int direction)>>();
        foreach (var tile in orderedTiles)
        {
            if (startTiles.Contains(tile)) continue;
            if (roomAt.TryGetValue(tile, out var room))
            {
                foreach (var direction in Directions)
                {
                    var next = tile + direction;
                    if (!paths.Contains(next) || roomAt.TryGetValue(next, out var nextRoom) && nextRoom == room) continue;
                    if (!roomDoors.TryGetValue(room, out var doors))
                        roomDoors.Add(room, doors = new List<(Vector3Int, Vector3Int)>());
                    doors.Add((tile, direction));
                }
                continue;
            }

            int exits = 0;
            foreach (var direction in Directions)
                if (paths.Contains(tile + direction)) exits++;
            if (exits < 3) continue;
            foreach (var direction in Directions)
                if (paths.Contains(tile + direction) && paths.Contains(tile + direction * 2))
                    junctionArms.Add((tile, direction));
        }

        var markers = new List<Marker>();
        foreach (var arm in junctionArms)
            AddMarker(arm, true);
        foreach (var tile in orderedTiles)
        {
            if (!roomAt.TryGetValue(tile, out var room) || !roomDoors.TryGetValue(room, out var doors)) continue;
            foreach (var door in doors)
            {
                if (door.origin != tile || !HasSeparateDoor(doors, door.origin, generator.corridorWidth)) continue;
                AddMarker(door, false);
            }
        }
        return markers;

        void AddMarker((Vector3Int origin, Vector3Int direction) arm, bool atJunction)
        {
            if (markers.Count >= MaxMarkers) return;
            Room destination = FirstRoom(arm.origin, arm.direction, paths, roomAt, startTiles);
            if (destination == null || destination.type == RoomType.Normal || destination.type == RoomType.Start) return;
            var marker = new Marker(arm.origin, arm.direction, destination, atJunction);
            Vector3 center = marker.Center(generator);
            if (!FitsFloor(generator, marker, center)) return;
            foreach (var existing in markers)
            {
                float spacing = existing.Destination == destination ? RepeatSpacing : MinSpacing;
                if ((existing.Center(generator) - center).sqrMagnitude < spacing * spacing) return;
            }
            markers.Add(marker);
        }
    }

    private static bool HasSeparateDoor(List<(Vector3Int origin, Vector3Int direction)> doors, Vector3Int origin, int width)
    {
        int spacing = Mathf.Max(3, width);
        foreach (var door in doors)
            if ((door.origin - origin).sqrMagnitude >= spacing * spacing) return true;
        return false;
    }

    private static Room FirstRoom(Vector3Int origin, Vector3Int direction, HashSet<Vector3Int> paths,
        Dictionary<Vector3Int, Room> roomAt, HashSet<Vector3Int> startTiles)
    {
        roomAt.TryGetValue(origin, out var source);
        var first = origin + direction;
        var seen = new HashSet<Vector3Int> { origin, first };
        var pending = new Queue<(Vector3Int tile, int distance)>();
        pending.Enqueue((first, 1));
        Room destination = null;
        int bestDistance = MaxLookAhead + 1;
        while (pending.Count > 0)
        {
            var (tile, distance) = pending.Dequeue();
            if (distance > MaxLookAhead || distance > bestDistance) break;
            if (startTiles.Contains(tile))
            {
                // A start room is also a possible next room, but has no special marker.
                return null;
            }
            if (roomAt.TryGetValue(tile, out var room))
            {
                if (room == source) continue;
                // Equal routes to distinct rooms are ambiguous; leave the branch unmarked.
                if (destination != null && destination != room) return null;
                destination = room;
                bestDistance = distance;
                continue;
            }
            foreach (var step in Directions)
            {
                var next = tile + step;
                if (paths.Contains(next) && seen.Add(next)) pending.Enqueue((next, distance + 1));
            }
        }
        return destination;
    }

    private static bool FitsFloor(DungeonGenerator_ChunkMesh generator, Marker marker, Vector3 center)
    {
        Vector3 forward = marker.Direction;
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        foreach (int x in new[] { -1, 0, 1 })
        foreach (int z in new[] { -1, 0, 1 })
        {
            var tile = generator.WorldToTile(center + x * 1.08f * side + z * 1.08f * forward);
            if (!generator.IsFloorTile(tile) || generator.IsWallTile(tile)) return false;
        }
        return true;
    }

    private static void AddSegment(DungeonGenerator_ChunkMesh generator, Vector3Int start, Vector3Int end,
        HashSet<Vector3Int> paths)
    {
        var direction = new Vector3Int(Mathf.Clamp(end.x - start.x, -1, 1), 0, Mathf.Clamp(end.z - start.z, -1, 1));
        int length = Mathf.Max(Mathf.Abs(end.x - start.x), Mathf.Abs(end.z - start.z));
        for (int i = 0; i <= length; i++)
        {
            var tile = start + direction * i;
            if (generator.IsFloorTile(tile) && !generator.IsWallTile(tile)) paths.Add(tile);
        }
    }

    private static int CompareTile(Vector3Int a, Vector3Int b) => a.x == b.x ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x);
}
