using System;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.AssetsManager;
using EFT.CameraControl;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Something worth a fortune lies near the player, with the game's own prompt to take it. The moment they do, it is
/// gone and something laughs behind them. It is only a shape: the raid never contains such an item.
/// </summary>
internal sealed class Treasure : Haunt
{
    internal override string Name => "Vanishing item";
    protected override string About => "Something very valuable lies near you, where you were not looking. When you take it, it is gone and something laughs. It is only a picture of an item: nothing is added to the raid, your inventory or your profile.";
    protected override float MinDread => 0.2f;
    protected override float Weight => 1f;
    protected override float Cooldown => 480f;
    internal override float Relief => 0.04f;
    internal override bool Running => _state != State.Off;
    // Everything else goes on while it lies there.
    internal override bool Busy => false;

    private enum State { Off, Loading, Placing, Lying }

    private const float LoadTime = 25f, PlaceTime = 30f, LieTime = 150f, Reach = 2.1f;

    // LEDX, graphics card, Bitcoin, red keycard, golden rooster, Roler, Tetriz, ophthalmoscope, defibrillator, VPX, COFDM, intelligence folder, THICC case.
    private static readonly string[] Kinds =
    {
        "5c0530ee86f774697952d952", "57347ca924597744596b4e71", "59faff1d86f7746c51718c9c", "5c1d0efb86f7744baf2e7b7b", "5bc9bc53d4351e00367fbcee",
        "59faf7ca86f7740dbe19f6c2", "5c12620d86f7743f8b198b72", "5af0534a86f7743b6f354284", "5c052e6986f7746b207bc3c9", "5c05300686f7746dce784e5d",
        "5c052f6886f7746b1e3db148", "5c12613b86f7743bbe2c3f76", "5c0a840b86f7742ffa4f2482",
    };

    private State _state;
    private Item _item;
    private Il2CppSystem.Threading.Tasks.Task _loading;
    private GameObject _object;
    private Vector3 _middle;
    private float _size, _until, _next;
    private string _name, _last;
    private bool _seen, _offered, _taken;
    private GamePlayerOwner _owner;
    private AvailableInteractionState _prompt;
    private Il2CppSystem.Action _take;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (!Singleton<ItemFactory>.Instantiated || !Singleton<ObjectsFactory>.Instantiated)
        {
            Detail = "The game's item models are not available.";
            return false;
        }
        _owner = Raid.Player.GetComponent<GamePlayerOwner>();
        if (!_owner || _owner.AvailableInteractionState == null)
        {
            Detail = "The game's prompt to take things was not found.";
            return false;
        }
        string kind;
        do kind = Kinds[Random.Range(0, Kinds.Length)]; while (kind == _last);
        _last = kind;
        // Belongs to nobody and lies nowhere. It is needed only to ask the game for its looks and its name.
        _item = Singleton<ItemFactory>.Instance.CreateItem(new MongoID(true).ToString(), kind, null);
        if (_item == null)
        {
            Detail = $"The game does not know the item {kind}.";
            return false;
        }
        _name = LocalizationExtensions.LocalizedName(_item);
        var models = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
        models.Add(_item.Prefab);
        _loading = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Online,
            models.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(), JobYieldPriority.General, null, default(Il2CppSystem.Threading.CancellationToken));
        _seen = _offered = _taken = false;
        _until = Raid.Clock + LoadTime;
        _state = State.Loading;
        Detail = $"{_name}. It appears where you are not looking. Press the key again to hear where.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        if (_state != State.Lying)
        {
            Detail = $"{_name} is not there yet.";
            return true;
        }
        var to = _middle - Raid.Head;
        to.y = 0f;
        float angle = Vector3.SignedAngle(Raid.Direction(0f), to, Vector3.up);
        string side = Mathf.Abs(angle) < 45f ? "in front of you" : Mathf.Abs(angle) > 135f ? "behind you" : angle < 0f ? "to your left" : "to your right";
        Detail = $"{_name} lies {to.magnitude:0.#} m away, {side}.";
        return true;
    }

    protected override void Run()
    {
        switch (_state)
        {
            case State.Loading:
                if (_loading.IsCompleted && !_loading.IsFaulted && !_loading.IsCanceled)
                {
                    Build();
                    _loading = null;
                    _state = State.Placing;
                    _until = Raid.Clock + PlaceTime;
                    _next = 0f;
                }
                else if (_loading.IsCompleted || Raid.Clock > _until) End($"its model did {(_loading.IsCompleted ? "not load" : "not load in time")}");
                break;

            case State.Placing:
                if (Raid.Clock > _until)
                {
                    End("there was no free spot out of your sight");
                    break;
                }
                if (Raid.Clock < _next || Raid.InFight) break;
                _next = Raid.Clock + 0.3f;
                if (!Spot(out var at)) break;
                Put(at);
                _state = State.Lying;
                _until = Raid.Clock + LieTime;
                // So that they turn round.
                Audio.Play("flick", _middle, 0.6f, 2.5f, 20f, 0.7f, 0.4f);
                Plugin.Logger.LogInfo($"Vanishing item: {_name} lies {Vector3.Distance(_middle, Raid.Head):0.0} m away.");
                break;

            case State.Lying:
                Lie();
                break;
        }
    }

    private void Lie()
    {
        if (!_object)
        {
            End("something removed it");
            return;
        }
        if (_taken)
        {
            // Not from within the game's own key press.
            Audio.Play("laugh", Raid.Head + Raid.Behind(25f) * 1.3f, 0.95f, 3f, 30f, 0.95f, 1.3f);
            Director.Scare(0.06f);
            End("you took it");
            return;
        }
        var eye = Raid.Camera.transform.position;
        var to = _middle - eye;
        float away = to.magnitude;
        bool inView = Raid.InView(_middle);
        if (!_seen && inView && away < 14f && !Raid.Hidden(eye, _middle + Vector3.up * 0.05f))
        {
            _seen = true;
            Plugin.Logger.LogInfo($"Vanishing item: in sight, {away:0.0} m away.");
        }
        if (!inView && (Raid.Clock > _until || away > 45f))
        {
            End(_seen ? "you left it there" : "you never saw it");
            return;
        }
        // The nearest the line of sight comes to it.
        float along = Vector3.Dot(to, Raid.Camera.transform.forward);
        float off = (to - Raid.Camera.transform.forward * along).magnitude;
        Offer(along > 0f && away < Reach + _size && off < _size + 0.12f && !Raid.Hidden(eye, _middle + Vector3.up * 0.05f));
    }

    /// <summary>The game's own prompt, which also handles the key. Anything real the player looks at goes first.</summary>
    private void Offer(bool near)
    {
        if (!_owner) return;
        var now = _owner.AvailableInteractionState.Value;
        bool ours = now != null && _prompt != null && now.Pointer == _prompt.Pointer;
        if (!near)
        {
            if (ours) _owner.InteractionsChangedHandler();
            return;
        }
        if (now != null) return;
        if (_prompt == null)
        {
            _take = (Action)(() => _taken = true);
            var actions = new Il2CppSystem.Collections.Generic.List<InteractionAction>();
            actions.Add(new InteractionAction { Name = "Take", TargetName = _name, Action = _take });
            _prompt = new AvailableInteractionState { Actions = actions };
        }
        _prompt.InitSelected();
        _owner.AvailableInteractionState.Value = _prompt;
        if (_offered) return;
        _offered = true;
        Plugin.Logger.LogInfo("Vanishing item: the game offers to take it.");
    }

    // ---- What it looks like ----

    /// <summary>
    /// Copies the shape of the model and gives the model straight back. The model itself belongs to the game, which uses
    /// it again for real items, and has colliders and more.
    /// </summary>
    private void Build()
    {
        var model = Singleton<ObjectsFactory>.Instance.CreateCleanLootPrefab(_item, ECameraType.Default, null);
        if (!model) throw new InvalidOperationException($"The game has no model for {_name}.");
        _object = new GameObject("ParanormalTreasure");
        int parts = 0;
        try
        {
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var source in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                var shape = source.GetComponent<MeshFilter>();
                // Only the finest of the shapes for different distances, and not the one that only casts a shadow.
                if (!shape || !shape.sharedMesh || source.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                if (Coarse(source.name)) continue;
                var part = new GameObject(source.name) { layer = source.gameObject.layer };
                part.transform.SetParent(_object.transform, false);
                part.transform.localPosition = source.transform.position;
                part.transform.localRotation = source.transform.rotation;
                part.transform.localScale = source.transform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
                part.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
                parts++;
            }
        }
        finally
        {
            AssetPoolObject.ReturnToPool(model, true);
        }
        if (parts == 0) throw new InvalidOperationException($"The model of {_name} has nothing to show.");
        _object.SetActive(false);
        Plugin.Logger.LogInfo($"Vanishing item: {_name}, {parts} parts.");
    }

    private static bool Coarse(string name)
    {
        int lod = name.LastIndexOf("LOD", StringComparison.OrdinalIgnoreCase);
        if (lod < 0) return name.Contains("shadow", StringComparison.OrdinalIgnoreCase);
        foreach (char digit in name.AsSpan(lod + 3))
            if (char.IsDigit(digit)) return digit != '0';
        return false;
    }

    /// <summary>Lying on its largest side, as if it had been dropped.</summary>
    private void Put(Vector3 at)
    {
        _object.SetActive(true);
        var place = _object.transform;
        place.position = at;
        var best = Quaternion.identity;
        float lowest = float.MaxValue;
        foreach (var turn in new[] { Quaternion.identity, Quaternion.Euler(90f, 0f, 0f), Quaternion.Euler(0f, 0f, 90f) })
        {
            place.rotation = turn;
            float high = Box().size.y;
            // As it was made, unless another way is clearly flatter.
            if (high >= lowest * 0.8f) continue;
            lowest = high;
            best = turn;
        }
        place.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * best;
        var box = Box();
        place.position += at - new Vector3(box.center.x, box.min.y - 0.002f, box.center.z);
        box = Box();
        _middle = box.center;
        _size = Mathf.Clamp(Mathf.Max(box.extents.x, box.extents.z), 0.05f, 0.4f);
    }

    private Bounds Box()
    {
        Bounds? box = null;
        foreach (var part in _object.GetComponentsInChildren<MeshRenderer>())
        {
            if (box is { } so)
            {
                so.Encapsulate(part.bounds);
                box = so;
            }
            else box = part.bounds;
        }
        return box ?? new Bounds(_object.transform.position, Vector3.one * 0.1f);
    }

    /// <summary>On a floor or a table near the player, within reach and out of view.</summary>
    private static bool Spot(out Vector3 at)
    {
        at = default;
        for (int i = 0; i < 24; i++)
        {
            var over = Raid.Head + Raid.Direction(Random.Range(0f, 360f)) * Random.Range(2.8f, 9f);
            if (Raid.InView(over) || Raid.Blocked(Raid.Head, over)) continue;
            if (!Physics.Raycast(over, Vector3.down, out var ground, 3f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            if (ground.normal.y < 0.94f || ground.distance < 0.5f || !Gore.Bare(ground) || Raid.InView(ground.point)) continue;
            // Free all round, and in sight from where the player stands.
            var middle = ground.point + Vector3.up * 0.3f;
            if (Physics.CheckSphere(middle, 0.24f, Raid.Solid, QueryTriggerInteraction.Ignore) || Raid.Hidden(Raid.Head, middle) || Raid.BotWithin(ground.point, 4f)) continue;
            // It must not hang over an edge.
            bool level = true;
            for (int k = 0; k < 4 && level; k++)
                level = Physics.Raycast(middle + Quaternion.Euler(0f, k * 90f, 0f) * Vector3.forward * 0.18f, Vector3.down, out var beside, 0.45f, Raid.Solid, QueryTriggerInteraction.Ignore) && Mathf.Abs(beside.point.y - ground.point.y) < 0.04f;
            if (!level) continue;
            at = ground.point;
            return true;
        }
        return false;
    }

    private void End(string why)
    {
        Plugin.Logger.LogInfo($"Vanishing item: {_name} is gone, {why}.");
        Reset();
    }

    protected override void Reset()
    {
        _state = State.Off;
        if (_object) Object.Destroy(_object);
        _object = null;
        // Never leave a prompt behind that leads nowhere.
        if (_owner && _prompt != null && _owner.AvailableInteractionState is { } shown && shown.Value is { } now && now.Pointer == _prompt.Pointer) _owner.InteractionsChangedHandler();
        _prompt = null;
        _take = null;
        _owner = null;
        _item = null;
        _loading = null;
    }
}
