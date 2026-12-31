using EFT.Interactive;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Paranormal;

/// <summary>Finds places behind the player and puts the game's own blood marks there.</summary>
internal static class Gore
{
    private static int _marks;

    internal static void NewRaid() => _marks = 0;

    internal static string Problem()
    {
        if (!Raid.Effects) return "The game's blood effects were not found.";
        if (Raid.Solid == 0) return "The game's wall and ground layers were not found.";
        return _marks >= Plugin.BloodLimit.Value ? "The limit of marks for this raid is reached." : null;
    }

    /// <summary>A bare surface out of the player's sight, that many metres away.</summary>
    internal static bool FindSpot(float nearest, float farthest, bool wall, out RaycastHit spot)
    {
        for (int i = 0; i < 24; i++)
        {
            var direction = Raid.Behind(75f);
            Vector3 from;
            float reach;
            if (wall)
            {
                from = Raid.Head;
                direction.y = Random.Range(-0.3f, 0.2f);
                direction.Normalize();
                reach = farthest;
            }
            else
            {
                // Look down from a point out there, unless a wall is in the way.
                var over = Raid.Head + direction * Random.Range(nearest, farthest);
                if (Raid.Blocked(Raid.Head, over)) continue;
                from = over;
                direction = Vector3.down;
                reach = 3.5f;
            }
            if (!Physics.Raycast(from, direction, out spot, reach, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            float distance = Vector3.Distance(spot.point, Raid.Head);
            if (distance < nearest || distance > farthest + 2f) continue;
            if (wall != Mathf.Abs(spot.normal.y) < 0.4f || !Bare(spot) || Raid.InView(spot.point)) continue;
            return true;
        }
        spot = default;
        return false;
    }

    /// <summary>Marks stay where they are put, so not on things that move.</summary>
    internal static bool Bare(RaycastHit hit)
    {
        var collider = hit.collider;
        return collider && !collider.attachedRigidbody && !collider.GetComponentInParent(Il2CppType.Of<WorldInteractiveObject>());
    }

    /// <summary>Several marks scattered over the surface around a spot, where the player is not looking unless they may see it.</summary>
    internal static int Splatter(Vector3 point, Vector3 normal, int count, bool seen = false)
    {
        count = Mathf.Max(1, Mathf.RoundToInt(count * Plugin.BloodAmount.Value));
        float radius = 0.12f * Mathf.Sqrt(count);
        var side = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        var up = Vector3.Cross(side, normal);
        int placed = 0;
        for (int i = 0; i < count && _marks < Plugin.BloodLimit.Value; i++)
        {
            var offset = i == 0 ? Vector2.zero : Random.insideUnitCircle * radius;
            var from = point + side * offset.x + up * offset.y + normal * 0.3f;
            // Follow the surface, and leave out marks that would hang over an edge.
            if (!Physics.Raycast(from, -normal, out var hit, 0.6f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            if (!Bare(hit) || !seen && Raid.InView(hit.point)) continue;
            Raid.Effects.EmitBloodOnEnvironment(hit.point, hit.normal);
            _marks++;
            placed++;
        }
        return placed;
    }
}

internal sealed class Blood : Haunt
{
    internal override string Name => "Blood";
    protected override string About => "Blood splatters appear behind you. Only for show: you are not hurt.";
    protected override float MinDread => 0.05f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 110f;
    internal override float Relief => 0.04f;

    protected override bool TryStart(float power)
    {
        Detail = Gore.Problem();
        if (Detail != null) return false;

        // At the peak it is on everything around.
        int spots = power < 0.85f ? 1 : 4;
        int size = Mathf.RoundToInt(Mathf.Lerp(5f, 16f, power));
        int placed = 0;
        var first = Vector3.zero;
        for (int i = 0; i < spots; i++)
        {
            bool wall = Random.value < 0.75f;
            if (!Gore.FindSpot(1.5f, 6f, wall, out var spot) && !Gore.FindSpot(1.5f, 6f, !wall, out spot)) continue;
            int marks = Gore.Splatter(spot.point, spot.normal, size);
            if (marks > 0 && placed == 0) first = spot.point;
            placed += marks;
        }
        if (placed == 0)
        {
            Detail = "No bare surface out of your sight nearby.";
            return false;
        }

        // Always heard, or the first ones go unnoticed behind the player.
        Audio.Play("splat", first, Mathf.Lerp(0.55f, 0.75f, power), 1.8f, 30f);
        Detail = $"{placed} marks, {Vector3.Distance(first, Raid.Head):0.#} m away.";
        return true;
    }

    protected override void Reset() => Gore.NewRaid();
}

/// <summary>Blood on the floor that is closer every time the player looks away.</summary>
internal sealed class BloodTrail : Haunt
{
    internal override string Name => "Blood trail";
    protected override string About => "A trail of blood that gets closer each time you look away.";
    protected override float MinDread => 0.55f;
    protected override float Weight => 0.8f;
    protected override float Cooldown => 400f;
    internal override float Relief => 0.12f;

    private const float FirstDistance = 8f, LastDistance = 1.8f;

    private int _step, _steps;
    private Vector3 _last;
    private bool _seen;
    private float _placedAt, _endsAt;

    internal override bool Running => _steps > 0;
    /// <summary>It waits for the player, so other things may happen meanwhile.</summary>
    internal override bool Busy => false;

    protected override bool TryStart(float power)
    {
        Detail = Gore.Problem();
        if (Detail != null) return false;
        _step = 0;
        _steps = 4;
        if (!Next())
        {
            Reset();
            Detail = "No bare floor out of your sight nearby.";
            return false;
        }
        _endsAt = Raid.Clock + 120f;
        Detail = $"First of {4} marks, {Vector3.Distance(_last, Raid.Head):0.#} m away.";
        return true;
    }

    private bool Next()
    {
        float distance = Mathf.Lerp(FirstDistance, LastDistance, _step / (_steps - 1f));
        if (!Gore.FindSpot(Mathf.Max(1.5f, distance - 1f), distance + 1f, false, out var spot)) return false;
        if (Gore.Splatter(spot.point, spot.normal, 4 + _step * 2) == 0) return false;
        Audio.Play("splat", spot.point, 0.3f + _step * 0.1f, 1.8f, 30f);
        _last = spot.point;
        _seen = false;
        _placedAt = Raid.Clock;
        _step++;
        return true;
    }

    protected override void Run()
    {
        if (_step >= _steps || Raid.Clock > _endsAt || Gore.Problem() != null)
        {
            Reset();
            return;
        }
        bool inView = Raid.InView(_last);
        if (inView && !Raid.Blocked(Raid.Head, _last + Vector3.up * 0.1f)) _seen = true;
        // Looked at it and away again, or never noticed it.
        float waited = Raid.Clock - _placedAt;
        if (inView || Raid.InFight || waited < 3f || (!_seen && waited < 25f)) return;
        if (!Next()) _placedAt = Raid.Clock;
    }

    protected override void Reset() => _steps = _step = 0;
}
