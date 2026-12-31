using System;
using BSG.CameraEffects;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Now and then night vision comes on in red instead of its usual colour, and stays so until it is
/// switched off. It is not one of the events the director picks: switching it on is the draw.
/// </summary>
internal sealed class RedVision : Haunt
{
    internal override string Name => "Red night vision";
    protected override string About => "Each time you switch on night vision, there is a chance that it comes on in red. Switch it off and on again to get the normal colour back. The chance is set under 8. Night vision.";
    /// <summary>More than there can be, so the director leaves it alone.</summary>
    protected override float MinDread => 2f;
    internal override bool Running => _goggles.Red || _scope.Red;
    internal override bool Busy => false;

    /// <summary>The game has two makes of night vision, an older and a newer one. Either may be in use.</summary>
    private sealed class Picture
    {
        private readonly NightVision _old;
        private readonly NightVisionController _new;
        internal readonly IntPtr Pointer;
        internal string Make => _old != null ? "older" : "newer";

        private Picture(NightVision old, NightVisionController fresh)
        {
            _old = old;
            _new = fresh;
            Pointer = old != null ? old.Pointer : fresh.Pointer;
        }

        internal static Picture Of(INightVision vision)
        {
            if (vision == null) return null;
            var old = vision.TryCast<NightVision>();
            if (old != null) return old ? new Picture(old, null) : null;
            var fresh = vision.TryCast<NightVisionController>();
            return fresh != null ? new Picture(null, fresh) : null;
        }

        /// <summary>False once the game has thrown the picture away.</summary>
        internal bool Alive => _old != null ? (bool)_old : _new._nightVisionEffect != null && _new._nightVisionEffect._material;
        internal bool On => _old != null ? _old.On : _new.On;
        internal bool Switching => _old != null ? _old.InProcessSwitching : _new.InProcessSwitching;

        internal Color Color
        {
            get => _old != null ? _old.Color : _new._color;
            set
            {
                if (_old != null)
                {
                    _old.Color = value;
                    _old.ApplySettings();
                    return;
                }
                // The controller hands its colour on every frame, but only this brings it to the screen.
                _new._color = value;
                _new._nightVisionEffect.CurrentColor = value;
                _new._nightVisionEffect.ApplySettings();
            }
        }
    }

    /// <summary>One night vision picture: that of the goggles, or that of a scope.</summary>
    private sealed class Tube
    {
        internal readonly string Name;
        internal Picture Effect;
        internal bool Red, WasOn;
        private Color _own, _red;

        internal Tube(string name) => Name = name;

        internal void Turn()
        {
            Red = true;
            Tint();
        }

        /// <summary>The goggles' own brightness, but red.</summary>
        private void Tint()
        {
            _own = Effect.Color;
            float bright = Mathf.Max(0.5f, _own.maxColorComponent) * 1.15f;
            _red = new Color(bright, bright * 0.07f, bright * 0.04f, _own.a);
            Effect.Color = _red;
        }

        /// <summary>Other goggles bring their own colour with them.</summary>
        internal void Keep()
        {
            if (Effect.Color != _red) Tint();
        }

        internal void Restore()
        {
            if (Red && Effect != null && Effect.Alive && Effect.Color == _red) Effect.Color = _own;
            Red = false;
        }
    }

    private static RedVision _self;
    private readonly Tube _goggles = new("goggles"), _scope = new("scope");
    /// <summary>The test key was pressed with night vision off: the next time is red.</summary>
    private bool _armed, _broken, _checked;

    public RedVision() => _self = this;

    protected override bool TryStart(float power)
    {
        var tube = _goggles.Effect is { Alive: true, On: true } ? _goggles : _scope.Effect is { Alive: true, On: true } ? _scope : null;
        if (tube == null)
        {
            _armed = true;
            Detail = "Switch on your night vision, and it will be red.";
            return true;
        }
        Turn(tube);
        Detail = "It is red until you switch it off.";
        return true;
    }

    internal override bool Poke()
    {
        if (!Running) return false;
        Detail = "It is red already. Switch it off and on again.";
        return true;
    }

    /// <summary>Every frame in a raid, whether it is running or not.</summary>
    internal static void Always()
    {
        var self = _self;
        if (self == null || self._broken) return;
        try
        {
            if (!self.Enabled)
            {
                if (self.Running) self.Reset();
                return;
            }
            var cameras = EFT.CameraControl.CameraManager.Instance;
            var goggles = cameras?.EffectsController?.NightVision;
            var picture = Picture.Of(goggles);
            if (goggles != null && !self._checked)
            {
                self._checked = true;
                if (picture == null) Plugin.Logger.LogWarning("Red night vision: the game uses an unknown make of night vision, so it cannot be coloured.");
                else Plugin.Logger.LogInfo($"Red night vision: ready, the {picture.Make} make.");
            }
            self.Watch(self._goggles, picture);
            self.Watch(self._scope, Picture.Of(cameras?.OpticCameraManager?.NightVision));
        }
        catch (Exception e)
        {
            self._broken = true;
            Plugin.Logger.LogError("Red night vision is off until the game restarts: " + e);
            try { self.Reset(); }
            catch (Exception inner) { Plugin.Logger.LogError(inner); }
        }
    }

    private void Watch(Tube tube, Picture effect)
    {
        if (effect is not { Alive: true })
        {
            tube.Effect = null;
            tube.Red = tube.WasOn = false;
            return;
        }
        if (tube.Effect == null || tube.Effect.Pointer != effect.Pointer)
        {
            tube.Restore();
            tube.Effect = effect;
            // Already on when first seen: that was no switch.
            tube.WasOn = effect.On;
        }
        bool on = effect.On;
        if (on && !tube.WasOn && !tube.Red)
        {
            float chance = Plugin.RedChance.Value / 100f;
            // More often for someone who is afraid.
            if (chance < 1f) chance *= 0.6f + 0.8f * Director.Dread;
            if (_armed || Random.value < chance) Turn(tube);
        }
        tube.WasOn = on;
        if (!tube.Red) return;
        if (on) tube.Keep();
        // Not before the picture is gone, or it would flash in its own colour.
        else if (!effect.Switching) tube.Restore();
    }

    private void Turn(Tube tube)
    {
        _armed = false;
        var before = tube.Effect.Color;
        tube.Turn();
        Audio.Play("static", Raid.Head + Raid.Direction(0f) * 0.3f, 0.25f, 1f, 6f, 0.7f, 1f);
        Director.Scare(0.02f);
        Plugin.Logger.LogInfo($"Red night vision: the {tube.Name} came on red instead of ({before.r:0.00}, {before.g:0.00}, {before.b:0.00}).");
    }

    protected override void Reset()
    {
        _armed = false;
        _goggles.Restore();
        _scope.Restore();
    }
}
