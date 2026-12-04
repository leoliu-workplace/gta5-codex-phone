using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private const int MaxSceneObjects = 250;
    private readonly List<Prop> trainerProps = new List<Prop>();
    private SceneRestore sceneRestore;

    private sealed class SceneRestore
    {
        public string Id;
        public string Call;
        public PresetObject[] Items;
        public Dictionary<int, Model> Models;
        public Vector3 Offset;
        public readonly List<Prop> Created = new List<Prop>();
        public DateTime Deadline;
    }

    private string PresetDirectory(string kind)
    {
        if (kind != "vehicle" && kind != "outfit" && kind != "scene" &&
            kind != "location" && kind != "weapons" && kind != "animation")
            throw new ArgumentException("预设类型支持车辆、衣着、场景、地点、武器和动作。");
        return Path.Combine(runtime, "voice-presets", kind);
    }

    private static string PresetName(string name)
    {
        string normalized = (name ?? "").Trim();
        if (normalized.Length < 1 || normalized.Length > 40 || normalized.Any(ch =>
            !char.IsLetterOrDigit(ch) && char.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark &&
            char.GetUnicodeCategory(ch) != UnicodeCategory.SpacingCombiningMark &&
            ch != ' ' && ch != '_' && ch != '-'))
            throw new ArgumentException("请输入一至四十个文字、数字或空格作为预设名。");
        return normalized;
    }

    private static string PresetFile(string directory, string name)
    {
        byte[] digest;
        using (var hash = SHA256.Create()) digest = hash.ComputeHash(Encoding.UTF8.GetBytes(name.ToUpperInvariant()));
        return Path.Combine(directory, BitConverter.ToString(digest).Replace("-", "") + ".json");
    }

    private string ListBackgroundPresets(Command req)
    {
        string directory = PresetDirectory(req.model);
        if (!Directory.Exists(directory)) return "这个类别还没有保存的语音预设。";
        var names = new List<string>();
        var paths = Directory.EnumerateFiles(directory, "*.json").OrderByDescending(File.GetLastWriteTimeUtc);
        foreach (string file in paths.Take(100))
        {
            try
            {
                var record = json.Deserialize<BackgroundPreset>(File.ReadAllText(file));
                if (record != null && record.Version == 1 && record.Kind == req.model)
                    names.Add(record.Name);
            }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
        var filtered = names.Where(name => string.IsNullOrWhiteSpace(req.text) ||
            name.IndexOf(req.text, StringComparison.OrdinalIgnoreCase) >= 0).Take(15).ToArray();
        return filtered.Length > 0 ? "可用预设有 " + string.Join("、", filtered) + "。" : "没有匹配的预设。";
    }

    private string SaveBackgroundPreset(Command req, Ped player)
    {
        string directory = PresetDirectory(req.model);
        string name = PresetName(req.text);
        string file = PresetFile(directory, name);
        if (File.Exists(file) && req.enabled != true)
            throw new ArgumentException("同名预设已存在。请明确要求覆盖，或换一个名字。");
        var record = new BackgroundPreset {
            Version = 1, Name = name, Kind = req.model, Position = ToVectorArray(player.Position), Heading = player.Heading
        };
        switch (record.Kind)
        {
            case "vehicle":
                var car = TrainerCar(player, req);
                if (car == null || !car.Exists()) throw new ArgumentException("请先进入要保存的车辆。");
                record.Model = car.Model.Hash;
                record.Heading = car.Heading;
                record.Position = ToVectorArray(car.Position);
                record.Vehicle = CaptureVehiclePreset(car);
                break;
            case "outfit":
                record.Model = player.Model.Hash;
                record.Slots = CaptureOutfit(player);
                break;
            case "scene":
                trainerProps.RemoveAll(prop => !prop.Exists());
                if (trainerProps.Count == 0) throw new ArgumentException("没有可以保存的助手生成道具。");
                record.Objects = trainerProps.Select(prop => new PresetObject {
                    Model = prop.Model.Hash, Position = ToVectorArray(prop.Position), Rotation = ToVectorArray(prop.Rotation),
                    Frozen = prop.IsPositionFrozen, Visible = prop.IsVisible
                }).ToArray();
                break;
            case "weapons":
                record.Weapons = CaptureWeapons(player);
                if (record.Weapons.Length == 0) throw new ArgumentException("角色当前没有可保存的武器。");
                break;
            case "animation":
                if (animationDictionary == null || animationName == null)
                    throw new ArgumentException("请先用助手播放要保存的角色动作。");
                record.Dictionary = animationDictionary;
                record.Animation = animationName;
                record.Loop = animationLoop;
                break;
        }
        Directory.CreateDirectory(directory);
        if (!WriteJson(file, record)) throw new ArgumentException("暂时无法写入预设，请重试。");
        return "已保存语音预设「" + name + "」。";
    }

    private string LoadBackgroundPreset(string id, Command req, Ped player)
    {
        string directory = PresetDirectory(req.model);
        string name = PresetName(req.text);
        string file = PresetFile(directory, name);
        if (!File.Exists(file)) throw new ArgumentException("没有找到这个语音预设。");
        var record = json.Deserialize<BackgroundPreset>(File.ReadAllText(file));
        if (record == null || record.Version != 1 || record.Kind != req.model)
            throw new ArgumentException("该预设的内容不适用于现在的接口。");
        switch (record.Kind)
        {
            case "vehicle":
                var carModel = new Model(record.Model);
                if (record.Vehicle == null || !carModel.IsInCdImage || !carModel.IsVehicle)
                    throw new ArgumentException("预设对应车辆未加载。");
                Vector3? originalPosition = null;
                if (req.target == "original")
                {
                    originalPosition = ReadVector(record.Position);
                    if (float.IsNaN(record.Heading) || float.IsInfinity(record.Heading))
                        throw new ArgumentException("车辆预设的朝向无效。");
                }
                PrepareSpawn(id, req, carModel, Color.Empty);
                spawning.StoredVehicle = record.Vehicle;
                if (originalPosition.HasValue)
                {
                    spawning.StoredPosition = originalPosition.Value;
                    spawning.StoredHeading = record.Heading;
                }
                return null;
            case "outfit":
                if (record.Model != player.Model.Hash)
                    throw new ArgumentException("请先切换到保存这套衣服时的同一人物模型。");
                RestoreOutfit(player, record.Slots);
                return "已载入衣着预设「" + name + "」。";
            case "location":
                var point = ReadVector(record.Position);
                if (req.target == "waypoint")
                {
                    Function.Call(Hash.SET_NEW_WAYPOINT, point.X, point.Y);
                    return "已为地点预设「" + name + "」设置地图标点。";
                }
                BeginTrainerAction(id, new Command {
                    action = "teleport", x = point.X, y = point.Y, z = point.Z, call = req.call
                }, player);
                return null;
            case "scene":
                BeginSceneRestore(id, req, player, record);
                return null;
            case "weapons":
                return RestoreWeapons(player, record.Weapons, name);
            case "animation":
                BeginTrainerAction(id, new Command {
                    action = "animation", model = record.Dictionary, text = record.Animation,
                    enabled = req.enabled ?? record.Loop, call = req.call
                }, player);
                return null;
            default:
                throw new ArgumentException("不支持这个预设类别。");
        }
    }

    private static float[] ToVectorArray(Vector3 vector) { return new[] { vector.X, vector.Y, vector.Z }; }

    private static Vector3 ReadVector(float[] stored)
    {
        if (stored == null || stored.Length != 3 ||
            stored.Any(value => float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) > 15000))
            throw new ArgumentException("预设里的位置或角度无效。");
        return new Vector3(stored[0], stored[1], stored[2]);
    }

    private static VehiclePreset CaptureVehiclePreset(Vehicle car)
    {
        var mods = car.Mods;
        return new VehiclePreset {
            Plate = mods.LicensePlate,
            PlateStyle = (int)mods.LicensePlateStyle,
            WheelType = (int)mods.WheelType,
            Tint = (int)mods.WindowTint,
            Primary = (int)mods.PrimaryColor,
            Secondary = (int)mods.SecondaryColor,
            CustomPrimary = mods.IsPrimaryColorCustom ? (int?)mods.CustomPrimaryColor.ToArgb() : null,
            CustomSecondary = mods.IsSecondaryColorCustom ? (int?)mods.CustomSecondaryColor.ToArgb() : null,
            Rim = (int)mods.RimColor,
            Pearl = (int)mods.PearlescentColor,
            Trim = (int)mods.TrimColor,
            Dashboard = (int)mods.DashboardColor,
            Smoke = mods.TireSmokeColor.ToArgb(),
            Neon = mods.NeonLightsColor.ToArgb(),
            NeonMask = Enumerable.Range(0, 4).Where(which => mods.IsNeonLightsOn((VehicleNeonLight)which))
                .Select(which => 1 << which).Sum(),
            Livery = mods.Livery,
            Extras = Enumerable.Range(0, 21).Where(extra => car.Extras[(VehicleExtraIndex)extra].Exists())
                .Select(extra => new PresetSlot { Slot = extra, Index = car.Extras[(VehicleExtraIndex)extra].Enabled ? 1 : 0 }).ToArray(),
            Parts = Enum.GetValues(typeof(VehicleModType)).Cast<VehicleModType>().Distinct()
                .Where(type => (int)type >= 0 && mods[type].Count > 0)
                .Select(type => new PresetSlot { Slot = (int)type, Index = mods[type].Index }).ToArray(),
            Toggles = Enum.GetValues(typeof(VehicleToggleModType)).Cast<VehicleToggleModType>().Distinct()
                .Where(type => mods[type].IsInstalled).Select(type => (int)type).ToArray()
        };
    }

    private static void RestoreVehiclePreset(Vehicle car, VehiclePreset saved)
    {
        var mods = car.Mods;
        mods.InstallModKit();
        var wheel = (VehicleWheelType)saved.WheelType;
        if (mods.AllowedWheelTypes.Contains(wheel)) mods.WheelType = wheel;
        mods.PrimaryColor = (VehicleColor)saved.Primary;
        mods.SecondaryColor = (VehicleColor)saved.Secondary;
        if (saved.CustomPrimary.HasValue) mods.CustomPrimaryColor = Color.FromArgb(saved.CustomPrimary.Value);
        if (saved.CustomSecondary.HasValue) mods.CustomSecondaryColor = Color.FromArgb(saved.CustomSecondary.Value);
        mods.RimColor = (VehicleColor)saved.Rim;
        mods.PearlescentColor = (VehicleColor)saved.Pearl;
        mods.TrimColor = (VehicleColor)saved.Trim;
        mods.DashboardColor = (VehicleColor)saved.Dashboard;
        mods.TireSmokeColor = Color.FromArgb(saved.Smoke);
        mods.NeonLightsColor = Color.FromArgb(saved.Neon);
        mods.WindowTint = (VehicleWindowTint)saved.Tint;
        if (ValidPlate(saved.Plate)) mods.LicensePlate = saved.Plate;
        if (saved.PlateStyle >= 0 && saved.PlateStyle <= 12)
            mods.LicensePlateStyle = (LicensePlateStyle)saved.PlateStyle;
        foreach (var part in saved.Parts ?? new PresetSlot[0])
        {
            if (!Enum.IsDefined(typeof(VehicleModType), part.Slot)) continue;
            var mod = mods[(VehicleModType)part.Slot];
            if (part.Index >= -1 && part.Index < mod.Count) mod.Index = part.Index;
        }
        foreach (int toggle in saved.Toggles ?? new int[0])
            if (Enum.IsDefined(typeof(VehicleToggleModType), toggle)) mods[(VehicleToggleModType)toggle].IsInstalled = true;
        if (saved.Livery >= -1 && saved.Livery < mods.LiveryCount) mods.Livery = saved.Livery;
        foreach (var extra in saved.Extras ?? new PresetSlot[0])
            if (extra.Slot >= 0 && extra.Slot <= 20 && car.Extras[(VehicleExtraIndex)extra.Slot].Exists())
                car.Extras[(VehicleExtraIndex)extra.Slot].Enabled = extra.Index == 1;
        for (int index = 0; index < 4; index++)
            mods.SetNeonLightsOn((VehicleNeonLight)index, (saved.NeonMask & (1 << index)) != 0);
    }

    private static PresetSlot[] CaptureOutfit(Ped player)
    {
        var slots = new List<PresetSlot>();
        for (int i = 0; i < 12; i++)
            slots.Add(new PresetSlot {
                Slot = i, Index = Function.Call<int>(Hash.GET_PED_DRAWABLE_VARIATION, player.Handle, i),
                Texture = Function.Call<int>(Hash.GET_PED_TEXTURE_VARIATION, player.Handle, i)
            });
        foreach (int i in new[] { 0, 1, 2, 6, 7 })
            slots.Add(new PresetSlot {
                Slot = i, IsProp = true, Index = Function.Call<int>(Hash.GET_PED_PROP_INDEX, player.Handle, i),
                Texture = Function.Call<int>(Hash.GET_PED_PROP_TEXTURE_INDEX, player.Handle, i)
            });
        return slots.ToArray();
    }

    private static void RestoreOutfit(Ped player, PresetSlot[] slots)
    {
        if (slots == null || slots.Length == 0 || slots.Length > 17)
            throw new ArgumentException("衣着预设没有有效组件。");
        var valid = new List<PresetSlot>();
        foreach (var item in slots)
        {
            if (item.IsProp && item.Slot >= 0 && item.Slot <= 7)
            {
                if (item.Index == -1 || item.Index >= 0 &&
                    item.Index < Function.Call<int>(Hash.GET_NUMBER_OF_PED_PROP_DRAWABLE_VARIATIONS, player.Handle, item.Slot) &&
                    item.Texture >= 0 && item.Texture < Function.Call<int>(Hash.GET_NUMBER_OF_PED_PROP_TEXTURE_VARIATIONS,
                        player.Handle, item.Slot, item.Index)) valid.Add(item);
            }
            else if (!item.IsProp && item.Slot >= 0 && item.Slot <= 11 && item.Index >= 0 && item.Texture >= 0 &&
                item.Index < Function.Call<int>(Hash.GET_NUMBER_OF_PED_DRAWABLE_VARIATIONS, player.Handle, item.Slot) &&
                item.Texture < Function.Call<int>(Hash.GET_NUMBER_OF_PED_TEXTURE_VARIATIONS, player.Handle, item.Slot, item.Index))
                valid.Add(item);
        }
        if (valid.Count == 0) throw new ArgumentException("这套衣着在当前模型上没有可用组件。");
        foreach (var item in valid)
        {
            if (!item.IsProp)
                Function.Call(Hash.SET_PED_COMPONENT_VARIATION, player.Handle, item.Slot, item.Index, item.Texture, 0);
            else if (item.Index < 0)
                Function.Call(Hash.CLEAR_PED_PROP, player.Handle, item.Slot);
            else
                Function.Call(Hash.SET_PED_PROP_INDEX, player.Handle, item.Slot, item.Index, item.Texture, true);
        }
    }

    private static PresetWeapon[] CaptureWeapons(Ped ped)
    {
        var hashes = Enum.GetValues(typeof(WeaponHash)).Cast<WeaponHash>()
            .Concat(new[] { ped.Weapons.Current?.Hash ?? WeaponHash.Unarmed }).Distinct();
        return hashes.Where(hash => hash != WeaponHash.Unarmed &&
                Function.Call<bool>(Hash.HAS_PED_GOT_WEAPON, ped.Handle, (uint)hash, false))
            .Select(hash => new PresetWeapon {
                Hash = (uint)hash,
                Ammo = Math.Max(0, Math.Min(9999, Function.Call<int>(Hash.GET_AMMO_IN_PED_WEAPON, ped.Handle, (uint)hash))),
                Tint = Function.Call<int>(Hash.GET_PED_WEAPON_TINT_INDEX, ped.Handle, (uint)hash),
                Components = Enum.GetValues(typeof(WeaponComponentHash)).Cast<WeaponComponentHash>().Distinct()
                    .Where(component => Function.Call<bool>(Hash.HAS_PED_GOT_WEAPON_COMPONENT, ped.Handle, (uint)hash, (uint)component))
                    .Select(component => (uint)component).ToArray()
            }).ToArray();
    }

    private static string RestoreWeapons(Ped ped, PresetWeapon[] stored, string name)
    {
        if (stored == null || stored.Length == 0 || stored.Length > 255)
            throw new ArgumentException("武器预设没有有效装备。");
        var supported = stored.Where(item => item.Hash != (uint)WeaponHash.Unarmed &&
            Function.Call<bool>(Hash.IS_WEAPON_VALID, item.Hash)).ToArray();
        if (supported.Length == 0) throw new ArgumentException("预设中的装备在当前版本均不可用。");
        foreach (var item in supported)
        {
            Function.Call(Hash.GIVE_WEAPON_TO_PED, ped.Handle, item.Hash, 0, false, false);
            foreach (uint component in item.Components ?? new uint[0])
                if (Function.Call<bool>(Hash.DOES_WEAPON_TAKE_WEAPON_COMPONENT, item.Hash, component))
                    Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_PED, ped.Handle, item.Hash, component);
            if (item.Tint >= 0 && item.Tint < Function.Call<int>(Hash.GET_WEAPON_TINT_COUNT, item.Hash))
                Function.Call(Hash.SET_PED_WEAPON_TINT_INDEX, ped.Handle, item.Hash, item.Tint);
            Function.Call(Hash.SET_PED_AMMO, ped.Handle, item.Hash, Math.Max(0, Math.Min(9999, item.Ammo)), false);
        }
        return "已载入武器预设「" + name + "」的 " + supported.Length + " 件装备。";
    }

    private void EnsureSceneCapacity(int count)
    {
        trainerProps.RemoveAll(prop => !prop.Exists());
        if (count < 1 || count > MaxSceneObjects - trainerProps.Count)
            throw new ArgumentException("助手道具总量上限为 250，请先清理道具或使用较小的场景。");
    }

    private void BeginSceneRestore(string id, Command req, Ped player, BackgroundPreset record)
    {
        if (sceneRestore != null) throw new ArgumentException("已有一个场景正在载入。");
        PresetObject[] objects = record.Objects;
        if (objects == null) throw new ArgumentException("场景预设没有道具。");
        EnsureSceneCapacity(objects.Length);
        var models = new Dictionary<int, Model>();
        foreach (var item in objects)
        {
            ReadVector(item.Position);
            ReadVector(item.Rotation);
            if (models.ContainsKey(item.Model)) continue;
            var model = new Model(item.Model);
            if (!model.IsValid || !model.IsInCdImage || model.IsVehicle || model.IsPed)
                throw new ArgumentException("场景里有道具模型无法使用。");
            models.Add(item.Model, model);
        }
        var offset = req.target == "nearby" ? player.Position - ReadVector(record.Position) : Vector3.Zero;
        sceneRestore = new SceneRestore {
            Id = id, Call = req.call, Items = objects, Models = models, Offset = offset,
            Deadline = DateTime.UtcNow.AddSeconds(22)
        };
        foreach (var model in models.Values) Function.Call(Hash.REQUEST_MODEL, model.Hash);
    }

    private void UpdateSceneRestore()
    {
        var work = sceneRestore;
        if (work == null) return;
        try
        {
            if (work.Call != null && work.Call != call)
                throw new ArgumentException("通话已结束，已取消本次场景载入。");
            if (DateTime.UtcNow > work.Deadline || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
                throw new ArgumentException("场景资源加载超时，或游戏进入了过场。");
            int limit = Math.Min(work.Items.Length, work.Created.Count + 8);
            for (int i = work.Created.Count; i < limit; i++)
            {
                var item = work.Items[i];
                var model = work.Models[item.Model];
                if (!model.IsLoaded) return;
                var obj = Prop.Create(model, ReadVector(item.Position) + work.Offset, ReadVector(item.Rotation), true, false);
                if (obj == null || !obj.Exists()) throw new ArgumentException("场景道具生成失败。");
                work.Created.Add(obj);
                obj.IsPersistent = true;
                obj.IsVisible = item.Visible;
                obj.IsPositionFrozen = item.Frozen;
            }
            if (work.Created.Count != work.Items.Length) return;
            trainerProps.AddRange(work.Created);
            lastProp = work.Created.Last();
            foreach (var model in work.Models.Values) model.MarkAsNoLongerNeeded();
            sceneRestore = null;
            Respond(work.Id, true, "场景已载入，共 " + work.Created.Count + " 件道具。");
        }
        catch (Exception error)
        {
            CancelSceneRestore();
            Respond(work.Id, false, error is ArgumentException ? error.Message : "场景载入没有完成。");
        }
    }

    private void CancelSceneRestore()
    {
        var work = sceneRestore;
        sceneRestore = null;
        if (work == null) return;
        foreach (var prop in work.Created.Where(prop => prop.Exists())) prop.Delete();
        foreach (var model in work.Models.Values) model.MarkAsNoLongerNeeded();
    }

    public sealed class BackgroundPreset
    {
        public int Version { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public int Model { get; set; }
        public float[] Position { get; set; }
        public float Heading { get; set; }
        public VehiclePreset Vehicle { get; set; }
        public PresetSlot[] Slots { get; set; }
        public PresetObject[] Objects { get; set; }
        public PresetWeapon[] Weapons { get; set; }
        public string Dictionary { get; set; }
        public string Animation { get; set; }
        public bool Loop { get; set; }
    }

    public sealed class PresetSlot
    {
        public int Slot { get; set; }
        public int Index { get; set; }
        public int Texture { get; set; }
        public bool IsProp { get; set; }
    }

    public sealed class VehiclePreset
    {
        public string Plate { get; set; }
        public int PlateStyle { get; set; }
        public int WheelType { get; set; }
        public int Tint { get; set; }
        public int Primary { get; set; }
        public int Secondary { get; set; }
        public int? CustomPrimary { get; set; }
        public int? CustomSecondary { get; set; }
        public int Rim { get; set; }
        public int Pearl { get; set; }
        public int Trim { get; set; }
        public int Dashboard { get; set; }
        public int Smoke { get; set; }
        public int Neon { get; set; }
        public int NeonMask { get; set; }
        public int Livery { get; set; }
        public PresetSlot[] Extras { get; set; }
        public PresetSlot[] Parts { get; set; }
        public int[] Toggles { get; set; }
    }

    public sealed class PresetObject
    {
        public int Model { get; set; }
        public float[] Position { get; set; }
        public float[] Rotation { get; set; }
        public bool Frozen { get; set; }
        public bool Visible { get; set; }
    }

    public sealed class PresetWeapon
    {
        public uint Hash { get; set; }
        public int Ammo { get; set; }
        public int Tint { get; set; }
        public uint[] Components { get; set; }
    }
}
