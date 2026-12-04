using System;
using System.Collections.Generic;
using System.Linq;
using GTA;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private static readonly Dictionary<WeaponHash, int> StoryWeaponKit = new Dictionary<WeaponHash, int> {
        { WeaponHash.Knife, 1 }, { WeaponHash.Pistol, 60 }, { WeaponHash.SawnOffShotgun, 40 },
        { WeaponHash.MicroSMG, 180 }, { WeaponHash.AssaultRifle, 180 }, { WeaponHash.SniperRifle, 24 },
        { WeaponHash.RPG, 5 }, { WeaponHash.Grenade, 8 }
    };
    private bool fireAmmo;
    private bool explosiveAmmo;
    private bool explosiveMelee;
    private Vehicle reducedGripCar;

    private void ApplyCheatEffects(Player player)
    {
        if (fireAmmo) player.SetFireAmmoThisFrame();
        if (explosiveAmmo) player.SetExplosiveAmmoThisFrame();
        if (explosiveMelee) player.SetExplosiveMeleeThisFrame();
    }

    private void ClearNewCheats()
    {
        fireAmmo = explosiveAmmo = explosiveMelee = false;
        if (reducedGripCar != null && reducedGripCar.Exists())
            Function.Call(Hash.SET_VEHICLE_REDUCE_GRIP, reducedGripCar.Handle, false);
        reducedGripCar = null;
    }

    private string ExecuteCheat(Command req, Ped player)
    {
        switch (req.text)
        {
            case "fire_ammo":
                fireAmmo = Enabled(req);
                if (fireAmmo) explosiveAmmo = false;
                return ToggleMessage("火焰弹", fireAmmo);
            case "explosive_ammo":
                explosiveAmmo = Enabled(req);
                if (explosiveAmmo) fireAmmo = false;
                return ToggleMessage("爆炸弹", explosiveAmmo);
            case "explosive_melee":
                explosiveMelee = Enabled(req);
                return ToggleMessage("爆炸近战", explosiveMelee);
            case "cheat_status":
                return string.Format("火焰弹{0}，爆炸弹{1}，爆炸近战{2}，车辆低抓地{3}。",
                    fireAmmo ? "开" : "关", explosiveAmmo ? "开" : "关", explosiveMelee ? "开" : "关",
                    reducedGripCar != null && reducedGripCar.Exists() ? "开" : "关");
            case "health_armor":
                player.Health = player.MaxHealth;
                player.Armor = Game.Player.MaxArmor;
                return "生命和护甲已加满。";
            case "weapon_kit":
                foreach (var item in StoryWeaponKit)
                {
                    if (!player.Weapons.HasWeapon(item.Key)) player.Weapons.Give(item.Key, item.Value, false, true);
                    else
                    {
                        var weapon = player.Weapons[item.Key];
                        if (weapon.Ammo < item.Value) weapon.Ammo = item.Value;
                    }
                }
                return "已领取单机武器套装并补足基础弹药。";
            case "parachute":
                player.Weapons.Give(WeaponHash.Parachute, 1, false, true);
                return "已领取降落伞。";
            case "recharge_ability":
                Game.Player.RefillSpecialAbility();
                return "角色特殊能力已补满。";
            case "low_grip":
                bool enable = Enabled(req);
                var car = enable ? player.CurrentVehicle : null;
                if (enable && (car == null || !car.Exists() || !car.Model.IsCar))
                    throw new ArgumentException("请先坐进要开启低抓地的汽车。");
                if (reducedGripCar != null && reducedGripCar.Exists())
                    Function.Call(Hash.SET_VEHICLE_REDUCE_GRIP, reducedGripCar.Handle, false);
                reducedGripCar = car;
                if (enable) Function.Call(Hash.SET_VEHICLE_REDUCE_GRIP, car.Handle, true);
                return ToggleMessage("车辆低抓地", enable);
            case "clear_effects":
                ClearNewCheats();
                return "已关闭本组弹药、近战和车辆低抓地效果。";
            default:
                throw new ArgumentException("找不到这个单机秘籍。可以问我支持哪些。" );
        }
    }

    private string ExplodeNearbyVehicles(Command req, Ped player)
    {
        bool execute = Enabled(req);
        if (req.text != "nearest" && req.text != "area")
            throw new ArgumentException("请选择最近一辆，或指定范围内的车辆。");
        if (req.text == "area" && !req.value.HasValue)
            throw new ArgumentException("请选择爆炸范围，单位是米。");
        int radius = Number(req, 5, 100, 30);
        int count = req.text == "nearest" ? 1 : req.index ?? 12;
        if (count < 1 || count > 12)
            throw new ArgumentException("一次可选择 1 到 12 辆车。");
        var center = player.Position;
        Vehicle own = player.CurrentVehicle;
        var targets = World.GetNearbyVehicles(center, radius)
            .Where(car => car.Exists() && car != own && !car.IsDead &&
                (car.Model.IsCar || car.Model.IsBike) &&
                !Function.Call<bool>(Hash.IS_ENTITY_A_MISSION_ENTITY, car.Handle))
            .OrderBy(car => (car.Position - center).Length()).Take(count).ToArray();
        if (targets.Length == 0)
            return string.Format("{0} 米以内没有符合条件的普通车辆。", radius);
        if (!execute)
            return string.Format("预览：{0} 米以内选中 {1} 辆普通车，最近约 {2:0} 米。", radius, targets.Length,
                (targets[0].Position - center).Length());
        foreach (var target in targets) target.Explode();
        return string.Format("已引爆 {0} 辆附近的游戏车辆。", targets.Length);
    }
}
