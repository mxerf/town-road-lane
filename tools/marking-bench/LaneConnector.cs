using Game.Net;
using Unity.Mathematics;

namespace MarkingBench;

/// <summary>
/// Which lanes the game joins at an ordinary junction. Follows
/// Game.Net.LaneSystem.CreateNodeCarLanes for roads that carry cars only and have no forbidden
/// turns: the lanes of one road are handed out to left turns, straight on and right turns, and
/// where a road has more lanes on one side, the spare ones are marked <c>Unsafe</c>.
/// </summary>
internal static class LaneConnector
{
    public static IEnumerable<(LaneEnd from, LaneEnd to, CarLaneFlags flags)> Connect(List<LaneEnd> sources, List<LaneEnd> allTargets, List<LaneEnd> allSources, bool leftHand)
    {
        // Left to right, as the driver sees them.
        List<LaneEnd> from = [.. sources.OrderBy(s => math.dot(RightOf(s.Heading), s.Position))];
        List<LaneEnd> to = [.. allTargets.OrderBy(t => OrderFrom(from[0], t))];
        if (to.Count == 0) yield break;

        // Targets by the turn that leads to them. The outer groups on both sides can be U-turns.
        LaneEnd first = from[0], last = from[^1];
        var uLeft = CountGroups(to, 0, +1, to.Count, t => Turn(first, t) is { turn: true, right: false, uturn: true });
        var uRight = CountGroups(to, to.Count - 1, -1, to.Count - uLeft, t => Turn(last, t) is { turn: true, right: true, uturn: true });
        int ownLeft = CountOwn(to, uLeft, false, first), ownRight = CountOwn(to, uRight, true, last);
        var left = CountGroups(to, uLeft, +1, to.Count - uLeft - uRight, t => Turn(first, t) is { turn: true, right: false });
        var right = CountGroups(to, to.Count - 1 - uRight, -1, to.Count - uLeft - uRight - left, t => Turn(last, t) is { turn: true, right: true });

        int n = from.Count;
        int uTurns = uLeft + uRight, usable = to.Count - uTurns, straight = usable - left - right;
        if (ownLeft + ownRight == to.Count) ownLeft = ownRight = 0;

        // How many source lanes serve each movement.
        int served = math.min(n, usable), turns = left + right;
        int freeULeft = uLeft - ownLeft, freeURight = uRight - ownRight;
        (int nULeft, int nURight) = Share(n - served, freeULeft, freeURight, leftHand, preferBigger: false);
        nULeft = math.min(freeULeft, nULeft);
        nURight = math.min(freeURight, nURight);
        int nStraight = math.min(served, straight);
        if (nStraight >= 2 && usable >= 4)
        {
            int forTurns = math.max(0, math.max(left, right) - 1) * n / (usable - 1);
            nStraight = math.clamp(n - forTurns, 1, nStraight);
        }
        (int nLeft, int nRight) = Share(served - nStraight, left, right, leftHand, preferBigger: true);
        nLeft = math.min(left, nLeft);
        nRight = math.min(right, nRight);
        int spare = n - nStraight - nULeft - nURight - nLeft - nRight;
        if (spare > 0)
        {
            if (straight > 0) nStraight += spare;
            else if (turns > 0) { var (l, r) = Split(spare, left, right, leftHand); nLeft += l; nRight += r; }
            else if (freeULeft + freeURight > 0) { var (l, r) = Split(spare, freeULeft, freeURight, leftHand); nULeft += l; nURight += r; }
            else if (uTurns > 0) { var (l, r) = Split(spare, uLeft, uRight, leftHand); nULeft += l; nURight += r; }
            else nStraight += spare;
        }

        // A turn into more lanes than it has may borrow the lane next to it.
        int useULeft = math.max(nULeft, uLeft != 0 ? 1 : 0), useURight = math.max(nURight, uRight != 0 ? 1 : 0);
        int useLeft = nLeft + (left > nLeft && n > nLeft ? 1 : 0), useRight = nRight + (right > nRight && n > nRight ? 1 : 0);
        if (nStraight == 0 && useLeft > nLeft && useRight > nRight)
        {
            if (useRight > useLeft) useRight = math.max(1, useRight - 1);
            else if (useLeft > useRight) useLeft = math.max(1, useLeft - 1);
            else if (leftHand ? useLeft <= 1 : useRight > 1) useRight = math.max(1, useRight - 1);
            else useLeft = math.max(1, useLeft - 1);
        }

        for (int start = 0; start < to.Count;)
        {
            int size = GroupSize(to, start, +1);
            int after = to.Count - start - size;
            bool onLeft = start < uLeft + left, onRight = after < uRight + right;
            bool isUTurn = start < uLeft || after < uRight;
            bool isOwn = start < ownLeft || after < ownRight;
            int firstLane, lastLane;
            if (onRight)
            {
                (firstLane, lastLane) = isUTurn ? Slice(after, size, useURight, uRight) : Slice(after - uRight, size, useRight, right);
                int skipped = isUTurn ? 0 : nURight;
                (firstLane, lastLane) = (n - skipped - lastLane - 1, n - skipped - firstLane - 1);
            }
            else if (onLeft)
            {
                (firstLane, lastLane) = isUTurn ? Slice(start, size, useULeft, uLeft) : Slice(start - uLeft, size, useLeft, left);
                if (!isUTurn) { firstLane += nULeft; lastLane += nULeft; }
            }
            else if (nStraight == 0)
            {
                firstLane = lastLane = leftHand ? math.max(nULeft + nLeft - 1, 0) : math.min(nULeft + nLeft, n - 1);
            }
            else
            {
                (firstLane, lastLane) = Slice(start - uLeft - left, size, nStraight, straight);
                firstLane += nULeft + nLeft;
                lastLane += nULeft + nLeft;
            }

            bool noUTurnLane = isUTurn && (onRight ? nURight : nULeft) == 0;
            foreach (var (s, t, isSpare) in Pair(from, to, firstLane, lastLane - firstLane + 1, start, size, allSources))
            {
                CarLaneFlags flags = isSpare || isOwn || noUTurnLane ? CarLaneFlags.Unsafe : 0;
                if (isUTurn) flags |= onRight ? CarLaneFlags.UTurnRight : CarLaneFlags.UTurnLeft;
                else if (onRight) flags |= CarLaneFlags.TurnRight;
                else if (onLeft) flags |= CarLaneFlags.TurnLeft;
                yield return (s, t, flags);
            }
            start += size;
        }
    }

    /// <summary>Joins some lanes of the road to one group of targets. With unequal numbers they are
    /// lined up where the cars shift least, and the spare ones go to the nearest partner.</summary>
    private static IEnumerable<(LaneEnd from, LaneEnd to, bool isSpare)> Pair(List<LaneEnd> from, List<LaneEnd> to, int firstFrom, int fromCount, int firstTo, int toCount, List<LaneEnd> allSources)
    {
        int more = math.max(fromCount, toCount), fewer = math.min(fromCount, toCount);
        int lowest = 0, highest = more - fewer;
        if (toCount > fromCount)
        {
            // Lanes on the side other traffic comes from are left to it.
            int2 between = SourcesBetween(from[firstFrom], to[firstTo], allSources);
            int spare = more - fewer, others = between.x + between.y;
            if (others > 0)
            {
                int2 taken = between;
                if (others > spare)
                {
                    taken = between * spare / others;
                    if (spare >= 2 && math.all(between >= 1)) taken = math.max(taken, 1);
                }
                lowest += taken.x;
                highest -= taken.y;
            }
        }
        int fromShift = 0, toShift = 0;
        float best = float.MaxValue;
        for (int i = lowest; i <= highest; i++)
        {
            int f = firstFrom + math.max(i + fromCount - more, 0), t = firstTo + math.max(i + toCount - more, 0);
            float distance = math.max(ShiftSq(from[f], to[t]), ShiftSq(from[f + fewer - 1], to[t + fewer - 1]));
            if (distance >= best) continue;
            best = distance;
            fromShift = math.min(more - toCount - i, 0);
            toShift = math.min(more - fromCount - i, 0);
        }
        for (int i = 0; i < more; i++)
        {
            int f = i + fromShift, t = i + toShift;
            bool isSpare = f < 0 || f >= fromCount || t < 0 || t >= toCount;
            yield return (from[firstFrom + math.clamp(f, 0, fromCount - 1)], to[firstTo + math.clamp(t, 0, toCount - 1)], isSpare);
        }
    }

    /// <summary>Squared distance between two lanes, less what the way straight ahead takes.</summary>
    private static float ShiftSq(LaneEnd from, LaneEnd to)
    {
        float ahead = math.max(0f, math.dot(from.Heading, to.Heading) * -0.5f) * math.distance(from.Position, to.Position);
        return math.distancesq(from.Position + from.Heading * ahead, to.Position + to.Heading * ahead);
    }

    private static int2 SourcesBetween(LaneEnd source, LaneEnd target, List<LaneEnd> allSources)
    {
        float2 across = RightOf(target.Position - source.Position);
        int2 result = 0;
        foreach (LaneEnd other in allSources)
        {
            if (other.Road == source.Road || Turn(other, target).uturn) continue;
            result += math.dot(across, target.Position - other.Position) > 0f ? new int2(1, 0) : new int2(0, 1);
        }
        return result;
    }

    /// <summary>First and last of the <paramref name="lanes"/> source lanes that serve targets
    /// [start, start + size) out of <paramref name="targets"/>.</summary>
    private static (int first, int last) Slice(int start, int size, int lanes, int targets)
        => ((start * lanes + (lanes > targets ? targets - 1 : 0)) / targets, ((start + size) * lanes + targets - 1) / targets - 1);

    private static (int left, int right) Share(int lanes, int left, int right, bool leftHand, bool preferBigger)
    {
        int both = left + right;
        int l = math.min(left, math.max(0, lanes * left + both - 1) / math.max(1, both));
        int r = math.min(right, math.max(0, lanes * right + both - 1) / math.max(1, both));
        if (l + r <= lanes) return (l, r);
        bool keepRight = !preferBigger ? !leftHand : left == right ? leftHand : right > left;
        return keepRight ? (lanes - r, r) : (l, lanes - l);
    }

    private static (int left, int right) Split(int lanes, int left, int right, bool leftHand)
    {
        int both = left + right;
        int l = (lanes * left + both - 1) / both, r = (lanes * right + both - 1) / both;
        if (l + r > lanes) { if (leftHand) l = lanes - r; else r = lanes - l; }
        return (l, r);
    }

    /// <summary>Counts targets from one end while the last one of each group passes.</summary>
    private static int CountGroups(List<LaneEnd> to, int start, int step, int limit, Func<LaneEnd, bool> passes)
    {
        int count = 0;
        while (count < limit)
        {
            int size = GroupSize(to, start + count * step, step);
            if (count + size > limit || !passes(to[start + (count + size - 1) * step])) break;
            count += size;
        }
        return count;
    }

    /// <summary>How many of the U-turn targets, counted up to the last such group, are on the road
    /// itself.</summary>
    private static int CountOwn(List<LaneEnd> to, int uTurns, bool fromRight, LaneEnd source)
    {
        int own = 0;
        for (int i = 0; i < uTurns; i++)
            if (to[fromRight ? to.Count - 1 - i : i].Road == source.Road && source.Road.Median <= 0f) own = i + 1;
        return own;
    }

    private static int GroupSize(List<LaneEnd> to, int start, int step)
    {
        int size = 1;
        for (int i = start + step; i >= 0 && i < to.Count && to[i].Road == to[start].Road; i += step) size++;
        return size;
    }

    private static float OrderFrom(LaneEnd source, LaneEnd target)
    {
        float2 way = math.normalizesafe(target.Position - source.Position - target.Heading);
        float across = math.dot(RightOf(source.Heading), way);
        return math.dot(source.Heading, way) > 0f ? across * 0.5f : (across >= 0f ? 1f : -1f) - across * 0.5f;
    }

    private static (bool turn, bool right, bool uturn) Turn(LaneEnd source, LaneEnd target)
    {
        bool turn = NetUtils.IsTurn(source.Position, source.Heading, target.Position, target.Heading, out bool right, out _, out bool uturn);
        return (turn, right, uturn);
    }

    private static float2 RightOf(float2 v) => new(v.y, -v.x);
}
