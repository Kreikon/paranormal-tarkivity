using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using EFT.Communications;
using EFT.Interactive;
using EFT.UI;
using EFT.UI.BattleTimer;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>One way for the interface to lie.</summary>
internal abstract class Trick
{
    internal abstract string Name { get; }
    internal virtual float MinDread => 0.12f;
    /// <summary>Times per raid. Once the player expects it, it stops working.</summary>
    internal virtual int Limit => 2;
    /// <summary>Believing it could get the player killed.</summary>
    internal virtual bool Unfair => false;
    /// <summary>Waiting for the player to do something, so other events may go on.</summary>
    internal virtual bool Waiting => false;

    internal string Detail = "";
    internal int Used;
    internal bool Broken;

    /// <summary>False if it cannot be done now, with the reason in Detail.</summary>
    internal abstract bool Begin();
    /// <summary>Every frame. False once it is over.</summary>
    internal abstract bool Go();
    internal virtual void End() { }

    protected static EftBattleUIScreen Screen
    {
        get
        {
            var ui = MonoBehaviourSingleton<CommonUI>.Instance;
            var screen = ui ? ui.EftBattleUIScreen : null;
            return screen && screen.isActiveAndEnabled ? screen : null;
        }
    }

    protected static ExtractionTimersPanel Timers
    {
        get
        {
            var ui = MonoBehaviourSingleton<GameUI>.Instance;
            var panel = ui ? ui.TimerPanel : null;
            return panel && panel.isActiveAndEnabled ? panel : null;
        }
    }

    protected bool No(string why)
    {
        Detail = why;
        return false;
    }
}

/// <summary>The interface lies for a few seconds. Only what it shows changes, never the real value.</summary>
internal sealed class Paranoia : Haunt
{
    internal override string Name => "Paranoia";
    protected override string About => "The game's interface lies to you for a few seconds: prompts, messages, the health panel, the raid timer, extracts that do not exist, your silhouette, the extract countdown. Only the display changes, never your real health, time or items.";
    protected override float MinDread => 0.12f;
    protected override float Cooldown => 140f;
    internal override bool Running => _current != null;
    internal override bool Busy => _current is { Waiting: false };

    private static readonly Trick[] Tricks =
    {
        new Silhouette(), new Dying(), new Elsewhere(), new Prompt(), new Message(), new Hurt(), new Subtitle(), new Timer(), new Countdown(), new Magazine(), new Exit(),
    };

    private Trick _current;
    private IntPtr _raid;
    private int _nextTest;

    protected override bool TryStart(float power)
    {
        if (Raid.Leaving)
        {
            Detail = "Not while you are at an extract.";
            return false;
        }
        if (_raid != Raid.World.Pointer)
        {
            _raid = Raid.World.Pointer;
            foreach (var trick in Tricks) trick.Used = 0;
        }

        // The test key goes through them in order, and says why one cannot be done.
        if (Haunts.Testing)
        {
            for (int i = 0; i < Tricks.Length; i++)
            {
                var trick = Tricks[_nextTest++ % Tricks.Length];
                if (!trick.Broken && (!trick.Unfair || Plugin.UnfairLies.Value)) return Try(trick);
            }
            Detail = "Every trick is switched off, see the log.";
            return false;
        }

        var options = new List<Trick>();
        foreach (var trick in Tricks)
            if (!trick.Broken && trick.Used < trick.Limit && power >= trick.MinDread && (!trick.Unfair || Plugin.UnfairLies.Value)) options.Add(trick);
        while (options.Count > 0)
        {
            int index = Random.Range(0, options.Count);
            if (Try(options[index])) return true;
            options.RemoveAt(index);
        }
        if (Detail == "") Detail = "No trick left for this raid.";
        return false;
    }

    private bool Try(Trick trick)
    {
        trick.Detail = "";
        bool begun = false;
        try { begun = trick.Begin(); }
        catch (Exception e) { Break(trick, e); }
        Detail = $"{trick.Name}. {trick.Detail}";
        if (!begun)
        {
            Clean(trick);
            return false;
        }
        trick.Used++;
        _current = trick;
        return true;
    }

    protected override void Run()
    {
        // Nobody should be misled while being shot at or on the way out.
        if (Raid.InFight || Raid.Leaving)
        {
            Stop();
            return;
        }
        bool more = false;
        try { more = _current.Go(); }
        catch (Exception e) { Break(_current, e); }
        if (!more) Stop();
    }

    /// <summary>The test key drops the trick it is on, so that the next one can start.</summary>
    internal override bool Poke()
    {
        if (_current != null) Stop();
        return false;
    }

    private static void Break(Trick trick, Exception e)
    {
        trick.Broken = true;
        trick.Detail = "Switched off after an error, see the log.";
        Plugin.Logger.LogError($"Paranoia: \"{trick.Name}\" is off until the game restarts: {e}");
    }

    private static void Clean(Trick trick)
    {
        try { trick.End(); }
        catch (Exception e) { Break(trick, e); }
        Lies.End();
    }

    protected override void Reset()
    {
        var trick = _current;
        _current = null;
        if (trick != null) Clean(trick);
    }

    // ---- The tricks ----

    /// <summary>The prompt on a door or a body says something else. The key still does what it always does.</summary>
    private sealed class Prompt : Trick
    {
        internal override string Name => "Prompt";
        internal override bool Waiting => !_lying;

        private static readonly string[] Shut = { "KNOCK", "DON'T", "LET IT OUT" };
        private static readonly string[] Open = { "HIDE", "KEEP IT OUT", "TOO LATE" };
        private static readonly string[] Body = { "WAKE UP", "APOLOGIZE", "LIE DOWN" };

        private InteractionButton _button;
        private IntPtr _object;
        private bool _lying;
        private float _giveUp, _until, _seen;

        internal override bool Begin()
        {
            _lying = false;
            _seen = 0f;
            _giveUp = Raid.Clock + 120f;
            Detail = "The next door or body you look at, within 2 minutes.";
            return true;
        }

        internal override bool Go()
        {
            var target = Raid.Player.InteractableObject;
            if (_lying)
            {
                bool gone = !_button || !_button.isActiveAndEnabled || !target || target.Pointer != _object;
                if (!gone)
                {
                    _seen += Raid.Dt;
                    return Raid.Clock < _until;
                }
                Lies.End();
                _lying = false;
                // Only a glance: they may not have noticed.
                if (_seen > 0.8f) return false;
            }
            if (Raid.Clock > _giveUp) return false;
            if (!target) return true;

            string[] words = Words(target);
            var screen = words == null ? null : Screen;
            var place = screen ? screen.ActionPanel?._interactionButtonsContainer : null;
            if (!place) return true;
            var buttons = place.GetComponentsInChildren<InteractionButton>();
            if (buttons.Length == 0 || !buttons[0]._text) return true;

            _button = buttons[0];
            _object = target.Pointer;
            _lying = true;
            _until = Raid.Clock + Random.Range(2.5f, 4f);
            string word = words[Random.Range(0, words.Length)];
            Lies.Tell(_button._text, _ => word);
            Plugin.Logger.LogInfo($"Paranoia: the prompt \"{_button._text.text}\" reads \"{word}\".");
            return true;
        }

        private static string[] Words(InteractableObject target)
        {
            if (target.TryCast<Corpse>() != null) return Body;
            return target.TryCast<Door>()?.DoorState switch
            {
                EDoorState.Shut => Shut,
                EDoorState.Open => Open,
                _ => null,
            };
        }

        internal override void End()
        {
            _lying = false;
            _button = null;
        }
    }

    /// <summary>A message that looks like any other from the game.</summary>
    private sealed class Message : Trick
    {
        internal override string Name => "Message";

        private static readonly string[] Lines =
        {
            "Someone is looking at you", "You have been here before", "{0} has left the raid", "It is standing where you were",
            "Do not turn around", "{0} is not the only one in here", "It heard that",
        };

        private int _last = -1;

        internal override bool Begin()
        {
            int pick = Random.Range(0, Lines.Length);
            if (pick == _last) pick = (pick + 1) % Lines.Length;
            _last = pick;
            string line = string.Format(Lines[pick], Raid.Player.Profile.Nickname);
            NotificationManager.DisplaySingletonNotification(line, ENotificationDurationType.Default);
            Detail = $"\"{Lines[pick]}\".";
            return true;
        }

        internal override bool Go() => false;
    }

    /// <summary>The health panel comes up with a heavy bleed the player does not have.</summary>
    private sealed class Hurt : Trick
    {
        internal override string Name => "Health panel";
        internal override float MinDread => 0.2f;

        private GameObject _icon, _opened;
        private float _until;

        internal override bool Begin()
        {
            var screen = Screen;
            var panel = screen ? screen._characterHealthPanel : null;
            if (!panel) return No("The health panel is not on screen.");

            screen.PullUpHealth();
            var parts = new (string Name, BodyPartImage Part)[]
            {
                ("chest", panel._chestImage), ("stomach", panel._stomachImage), ("left arm", panel._leftHandImage),
                ("right arm", panel._rightHandImage), ("left leg", panel._leftLegImage), ("right leg", panel._rightLegImage),
            };
            var (name, part) = parts[Random.Range(0, parts.Length)];
            if (!part || !part._bodyPartImage) return No("The health panel has no picture of the " + name + ".");
            Lies.Tell(part._bodyPartImage, new Color(0.62f, 0.05f, 0.04f, 1f));
            AddIcon(panel);
            _until = Raid.Clock + 4f;
            Detail = $"A heavy bleed on the {name}{(_icon ? "" : ", without its icon")}.";
            return true;
        }

        /// <summary>A plain picture beside the real ones. It is no effect, only its likeness.</summary>
        private void AddIcon(CharacterHealthPanel panel)
        {
            var sprite = EFTHardSettings.Instance?.StaticIcons?.EffectIcons?.HeavyBleeding;
            var row = panel._effectsPanel;
            var model = panel._effectIconTemplate;
            if (!sprite || !row || !model) return;
            if (!row.activeSelf)
            {
                row.SetActive(true);
                _opened = row;
            }
            var size = model.RectTransform.rect.size;
            if (size.x < 8f || size.y < 8f) size = new Vector2(32f, 32f);
            _icon = new GameObject("ParanormalBleed");
            var box = _icon.AddComponent<RectTransform>();
            box.SetParent(row.transform, false);
            box.sizeDelta = size;
            var space = _icon.AddComponent<LayoutElement>();
            space.preferredWidth = size.x;
            space.preferredHeight = size.y;
            var image = _icon.AddComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }

        internal override bool Go() => Raid.Clock < _until;

        internal override void End()
        {
            if (_icon) UnityEngine.Object.Destroy(_icon);
            // The game may have found a real effect to show meanwhile.
            if (_opened && _opened.transform.childCount <= (_icon ? 1 : 0)) _opened.SetActive(false);
            _icon = _opened = null;
        }
    }

    /// <summary>A subtitle for a voice that is not there.</summary>
    private sealed class Subtitle : Trick
    {
        internal override string Name => "Subtitle";
        internal override float MinDread => 0.3f;

        private static readonly string[] Lines =
        {
            "[breathing, close]", "[footsteps stop]", "[someone says your name]", "[laughter, behind you]", "[scratching, inside the wall]", "[silence]",
        };

        private const float Length = 3.5f, Fade = 0.35f;
        private string _line;
        private float _start;

        internal override bool Begin()
        {
            _line = Lines[Random.Range(0, Lines.Length)];
            _start = Raid.Clock;
            Detail = $"\"{_line}\".";
            return true;
        }

        internal override bool Go()
        {
            float time = Raid.Clock - _start;
            if (time > Length) return false;
            Overlay.Subtitle(_line, Mathf.Clamp01(Mathf.Min(time, Length - time) / Fade));
            return true;
        }

        internal override void End() => Overlay.Subtitle(null, 0f);
    }

    /// <summary>The raid timer comes up by itself, stuck at an impossible time or running the wrong way.</summary>
    private sealed class Timer : Trick
    {
        internal override string Name => "Raid timer";
        internal override float MinDread => 0.35f;

        /// <summary>Below this the player really needs it.</summary>
        private const double Needed = 600;
        // The game wraps every run of digits in spacing tags, so the time has to be read without them.
        private static readonly Regex Tags = new("<[^>]*>"), Spacing = new("<mspace=[^>]*>"), Time = new(@"\d+:\d\d(:\d\d)?");

        private float _until, _start;

        internal override bool Begin()
        {
            var panel = Timers;
            var main = panel ? panel._mainTimerPanel : null;
            if (!main || !main.TimerText) return No("The raid timer is not on screen.");
            // The panel's own count stands still while it is hidden.
            double left = (main._dateTime.Ticks - EFT.DateTimeExtensions.UtcNow.Ticks) / (double)TimeSpan.TicksPerSecond;
            if (left < Needed) return No($"Only {left / 60:0} minutes left, so the timer stays honest.");

            panel.ShowTimer(false, false);
            _start = Raid.Clock;
            _until = Raid.Clock + 6f;
            bool stuck = Random.value < 0.5f;
            Lies.Tell(main.TimerText, truth => Rewrite(truth, found =>
            {
                bool hours = found.Groups[1].Success;
                if (stuck) return hours ? "0:06:66" : "06:66";
                // Upwards, and faster and faster.
                float passed = Raid.Clock - _start;
                int shown = (int)(left + passed * passed * 9f);
                return hours ? $"{shown / 3600}:{shown / 60 % 60:00}:{shown % 60:00}" : $"{shown / 60:00}:{shown % 60:00}";
            }));
            Detail = stuck ? "Stuck at 06:66." : "Running backwards.";
            return true;
        }

        private static string Rewrite(string truth, MatchEvaluator other)
        {
            string plain = Tags.Replace(truth, "");
            if (!Time.IsMatch(plain)) return truth;
            string lie = Time.Replace(plain, other);
            var spacing = Spacing.Match(truth);
            return spacing.Success ? Regex.Replace(lie, @"\d+", digits => spacing.Value + digits.Value + "</mspace>") : lie;
        }

        internal override bool Go()
        {
            if (Raid.Clock < _until) return true;
            var label = Timers?._mainTimerPanel?.TimerText;
            if (label) Plugin.Logger.LogInfo($"Paranoia: the raid timer ended up showing \"{Tags.Replace(label.text ?? "", "").Trim('\0', ' ')}\".");
            return false;
        }
    }

    /// <summary>Messages that count down the distance of something. Then it breathes.</summary>
    private sealed class Countdown : Trick
    {
        internal override string Name => "Countdown";
        internal override float MinDread => 0.55f;
        internal override int Limit => 1;

        private static readonly string[] Steps = { "40 m", "20 m", "5 m" };
        private int _step;
        private float _next;

        internal override bool Begin()
        {
            _step = 0;
            _next = Raid.Clock;
            Detail = "Something is coming closer.";
            return true;
        }

        internal override bool Go()
        {
            if (Raid.Clock < _next) return true;
            if (_step < Steps.Length)
            {
                NotificationManager.DisplaySingletonNotification(Steps[_step++], ENotificationDurationType.Default);
                _next = Raid.Clock + Random.Range(3.5f, 5f);
                return true;
            }
            Audio.Play("breath", Raid.Head + Raid.Behind(20f) * (Plugin.JumpScares.Value ? 0.7f : 3f), 0.9f, 2f, 20f, 0.88f);
            return false;
        }
    }

    /// <summary>Checking the magazine gives an answer that is no number.</summary>
    private sealed class Magazine : Trick
    {
        internal override string Name => "Magazine";
        internal override float MinDread => 0.4f;
        internal override bool Unfair => true;
        internal override bool Waiting => _until <= 0f;

        private float _giveUp, _until;

        internal override bool Begin()
        {
            if (!AmmoPatch.Works) return No("The game's ammo check is not noticed, see the log.");
            _until = 0f;
            _giveUp = Raid.Clock + 180f;
            AmmoPatch.Checked = false;
            Detail = "The next time you check your magazine, within 3 minutes.";
            return true;
        }

        internal override bool Go()
        {
            if (_until > 0f) return Raid.Clock < _until;
            if (!AmmoPatch.Checked) return Raid.Clock < _giveUp;
            var screen = Screen;
            var label = screen ? screen._ammoCountPanel?._ammoCount : null;
            if (!label) return false;
            Lies.Tell(label, _ => "Not enough");
            _until = Raid.Clock + 4f;
            Plugin.Logger.LogInfo("Paranoia: the magazine check lies.");
            return true;
        }
    }

    /// <summary>
    /// The list of extracts comes up with places in it that no map has. The real ones stay as they
    /// are, and the others are still there when the player opens the list again.
    /// </summary>
    private sealed class Elsewhere : Trick
    {
        internal override string Name => "Fake extract";
        internal override float MinDread => 0.3f;
        internal override int Limit => 3;
        internal override bool Waiting => Raid.Clock > _shown;

        // Nothing that could be taken for a real place.
        private static readonly (string Name, string Number, string Time)[] Places =
        {
            ("Hell", "66", "06:66"), ("Your Grave", "00", "00:00"), ("Purgatory", "99", "99:99"), ("Nowhere", "--", "--:--"),
            ("The Other Side", "13", "33:33"), ("Under The Floor", "-1", "-0:01"), ("Hell, Back Door", "67", "06:67"), ("You Never Left", "??", "??:??"),
        };
        private static readonly Regex Number = new(@"\d+\s*$");

        private readonly List<GameObject> _rows = new();
        private int _next;
        private float _shown, _until;

        internal override bool Begin()
        {
            var panel = Timers;
            if (!panel || !panel._container) return No("The list of extracts is not on screen.");
            panel.ShowTimer(true, true);
            ExitTimerPanel model = null;
            foreach (var exit in panel._container.GetComponentsInChildren<ExitTimerPanel>(true))
                if (exit && exit._pointName && exit._point && exit.gameObject.activeSelf) model = exit;
            if (!model) return No("No extract is listed.");

            float luck = Random.value;
            int count = luck < 0.55f ? 1 : luck < 0.85f ? 2 : 3;
            var names = new List<string>();
            for (int i = 0; i < count; i++)
            {
                var place = Places[_next++ % Places.Length];
                Add(model, place.Name, place.Number, place.Time);
                names.Add($"\"{place.Name}\"");
            }
            _shown = Raid.Clock + 8f;
            _until = Raid.Clock + 120f;
            Detail = $"{string.Join(", ", names)}, in the list for 2 minutes.";
            Plugin.Logger.LogInfo($"Paranoia: fake extracts made from \"{model._pointStatusLabel?.text}\" \"{model._pointName.text}\".");
            return true;
        }

        /// <summary>A copy of a real row that the game knows nothing about.</summary>
        private void Add(ExitTimerPanel model, string name, string number, string time)
        {
            var row = UnityEngine.Object.Instantiate((UnityEngine.Object)model.gameObject, model.transform.parent, false).Cast<GameObject>();
            _rows.Add(row);
            row.name = "ParanormalExtract";
            var fake = row.GetComponent<ExitTimerPanel>();
            // Without this it would look for the extract it belongs to.
            fake.enabled = false;
            fake._pointName.text = name;
            if (fake._pointStatusLabel) fake._pointStatusLabel.text = Number.Replace(fake._pointStatusLabel.text ?? "", number);
            if (fake._itemsObject) fake._itemsObject.SetActive(false);
            if (fake._discountStats) fake._discountStats.SetActive(false);
            if (fake._timerText)
            {
                fake._timerText.text = time;
                fake._timerText.color = new Color(0.8f, 0.09f, 0.07f, 1f);
                // Most extracts hide their time.
                for (var part = fake._timerText.transform; part && part.Pointer != row.transform.Pointer; part = part.parent) part.gameObject.SetActive(true);
            }
            row.SetActive(true);
            row.transform.SetAsLastSibling();
        }

        internal override bool Go() => Raid.Clock < _until;

        internal override void End()
        {
            foreach (var row in _rows)
                if (row) UnityEngine.Object.Destroy(row);
            _rows.Clear();
        }
    }

    /// <summary>The silhouette that shows the player's stance is upside down.</summary>
    private sealed class Silhouette : Trick
    {
        internal override string Name => "Silhouette";
        internal override float MinDread => 0.2f;

        private readonly List<(Transform Shape, Vector3 At, Vector3 Size, float Shift)> _shapes = new();
        private float _until, _next;

        internal override bool Begin()
        {
            var screen = Screen;
            var panel = screen ? screen._battleStancePanel : null;
            if (!panel || panel._battleStances == null) return No("The silhouette is not on screen.");
            foreach (var stance in panel._battleStances)
            {
                var shape = stance?.StanceObject ? stance.StanceObject.transform : null;
                if (!shape) continue;
                // Turned over about its middle, wherever its own anchor is.
                var area = shape.TryCast<RectTransform>();
                float middle = area ? area.rect.center.y * shape.localScale.y : 0f;
                _shapes.Add((shape, shape.localPosition, shape.localScale, 2f * middle));
            }
            if (_shapes.Count == 0) return No("The silhouette has no shapes.");
            _until = Raid.Clock + 9f;
            _next = 0f;
            Detail = $"Upside down for 9 seconds, {_shapes.Count} shapes.";
            return true;
        }

        internal override bool Go()
        {
            foreach (var (shape, at, size, shift) in _shapes)
            {
                if (!shape) continue;
                shape.localScale = new Vector3(size.x, -size.y, size.z);
                shape.localPosition = at + Vector3.up * shift;
            }
            // It hides by itself after a moment.
            if (Raid.Clock >= _next && Raid.Clock < _until - 1f)
            {
                _next = Raid.Clock + 2f;
                var screen = Screen;
                if (screen) screen.PullUpBattleStancePanel();
            }
            return Raid.Clock < _until;
        }

        internal override void End()
        {
            foreach (var (shape, at, size, _) in _shapes)
            {
                if (!shape) continue;
                shape.localScale = size;
                shape.localPosition = at;
            }
            _shapes.Clear();
        }
    }

    /// <summary>Only for the test key. Otherwise <see cref="LastWords"/> decides once per raid.</summary>
    private sealed class Dying : Trick
    {
        internal override string Name => "Extract countdown";

        internal override bool Begin()
        {
            if (!Haunts.Testing) return No("Decided at the start of the raid.");
            LastWords.Armed = true;
            Detail = "Your next extract countdown in this raid says \"Dying in\".";
            return true;
        }

        internal override bool Go() => false;
    }

    /// <summary>One of the extracts has another name for a moment.</summary>
    private sealed class Exit : Trick
    {
        internal override string Name => "Extract";
        internal override float MinDread => 0.55f;
        internal override int Limit => 1;
        internal override bool Unfair => true;

        private float _until;

        internal override bool Begin()
        {
            var panel = Timers;
            if (!panel || !panel._container) return No("The list of extracts is not on screen.");
            panel.ShowTimer(true, false);
            var exits = new List<ExitTimerPanel>();
            foreach (var exit in panel._container.GetComponentsInChildren<ExitTimerPanel>())
                if (exit && exit._pointName) exits.Add(exit);
            if (exits.Count == 0) return No("No extract is listed.");
            Lies.Tell(exits[Random.Range(0, exits.Count)]._pointName, _ => "BEHIND YOU");
            _until = Raid.Clock + 6f;
            Detail = "One extract is called \"BEHIND YOU\".";
            return true;
        }

        internal override bool Go() => Raid.Clock < _until;
    }
}

/// <summary>The player checked how much is left in the magazine.</summary>
public static class AmmoPatch
{
    internal static bool Works, Checked;

    public static void Postfix() => Checked = true;
}
