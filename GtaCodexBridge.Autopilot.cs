using System;
using System.Collections.Generic;
using System.Linq;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private const int DefaultAutopilotSpeed = 65;
    private const int AutopilotDrivingStyle = 786603;
    private AutopilotTrip autopilot;
    private DriverHandoff driverHandoff;
    private TripWait autopilotWait;
    private string lastAutopilotTrip;
    private readonly Dictionary<string, bool> finishedTrips = new Dictionary<string, bool>();
    private readonly Queue<string> finishedTripOrder = new Queue<string>();

    private sealed class TripWait
    {
        public string Request;
        public string Trip;
        public string Call;
        public DateTime Deadline;
    }

    private sealed class DriverHandoff
    {
        public Vehicle Car;
        public Ped Player;
        public DateTime Deadline;
    }

    private sealed class AutopilotTrip
    {
        public string Id;
        public string Call;
        public Vehicle Car;
        public Ped Player;
        public Ped Driver;
        public Model DriverModel;
        public bool Loading;
        public bool ReturnToDriver;
        public VehicleSeat PlayerSeat;
        public int? StoppedNearDestinationAt;
        public Vector3 Destination;
        public DateTime Deadline;
        public int Speed;
        public Blip DashboardRoute;
    }

    private void BeginAutopilot(string id, Command req, Ped player)
    {
        if (autopilot != null)
            throw new ArgumentException("自动驾驶已经开启。请先关闭，再更换目标。");
        if (driverHandoff != null)
            throw new ArgumentException("正在交还驾驶，请稍后再开启自动驾驶。");
        Vehicle car = player.CurrentVehicle;
        if (req.car_ref != null && car != ResolveSequenceEntity<Vehicle>(req.car_ref, "车辆"))
            throw new ArgumentException("请先坐进刚指定的那辆车，再启动自动驾驶。");
        if (car == null || !car.Exists() || !car.Model.IsCar || !car.IsDriveable)
            throw new ArgumentException("请先坐进一辆能开动的汽车。");
        var driver = car.GetPedOnSeat(VehicleSeat.Driver);
        if (driver != null && driver.Exists() && driver != player)
            throw new ArgumentException("驾驶位已经有人。请换一辆车。");
        bool playerDriving = driver == player;
        VehicleSeat playerSeat = VehicleSeat.Passenger;
        if (playerDriving)
        {
            var freeSeats = Enumerable.Range(0, car.PassengerCapacity).Select(index => (VehicleSeat)index)
                .Where(candidate => Function.Call<bool>(Hash.IS_VEHICLE_SEAT_FREE, car.Handle, (int)candidate, true)).ToArray();
            if (freeSeats.Length == 0)
                throw new ArgumentException("没有空乘客座，无法安排行驶中的换座。");
            playerSeat = freeSeats[0];
        }
        Vector3 destination;
        if (req.text == null || req.text == "waypoint")
        {
            var marker = World.WaypointBlip;
            if (marker == null || !marker.Exists())
                throw new ArgumentException("请先在地图上标出目的地。");
            destination = marker.Position;
        }
        else if (req.text == "coordinates") destination = Coordinates(req);
        else throw new ArgumentException("请指定地图标点或游戏地点坐标。");
        var node = new OutputArgument();
        if (!Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE, destination.X, destination.Y, destination.Z, node, 1, 3f, 0f))
            throw new ArgumentException("目的地附近没有找到可行驶的道路。请把标点放到路上。");
        destination = node.GetResult<Vector3>();
        if ((car.Position - destination).Length() < 12f)
            throw new ArgumentException("车辆已经在目的地附近。");
        var model = new Model("s_m_m_gentransport");
        if (!model.IsValid || !model.IsPed)
            throw new ArgumentException("游戏未能加载自动驾驶所需的司机模型。");
        int speed = Number(req, 10, 145, DefaultAutopilotSpeed);
        ReleaseVehicleHalt(car);
        Function.Call(Hash.REQUEST_MODEL, model.Hash);
        autopilot = new AutopilotTrip {
            Id = id, Call = req.call, Car = car, Player = player, ReturnToDriver = playerDriving, PlayerSeat = playerSeat,
            DriverModel = model, Loading = true, Destination = destination, Speed = speed,
            Deadline = DateTime.UtcNow.AddSeconds(4)
        };
    }

    private void UpdateAutopilot(Ped player)
    {
        if (driverHandoff != null)
            FinishDriverHandoff(player);
        var trip = autopilot;
        if (trip == null) return;
        if (!trip.Car.Exists() || !trip.Car.IsDriveable || player != trip.Player || player.CurrentVehicle != trip.Car ||
            Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            StopAutopilot(false);
            return;
        }
        if (!trip.Loading)
        {
            if (trip.Driver == null || !trip.Driver.Exists() || trip.Car.GetPedOnSeat(VehicleSeat.Driver) != trip.Driver)
                StopAutopilot(false);
            else if (Game.IsPaused)
                trip.StoppedNearDestinationAt = null;
            else if ((trip.Car.Position - trip.Destination).LengthSquared() <= 144f && trip.Car.Speed <= 0.75f)
            {
                if (!trip.StoppedNearDestinationAt.HasValue) trip.StoppedNearDestinationAt = Game.GameTime;
                if (Game.GameTime - trip.StoppedNearDestinationAt.Value >= 700) StopAutopilot(true, arrived: true);
            }
            else trip.StoppedNearDestinationAt = null;
            return;
        }
        if (trip.Call != null && trip.Call != call || DateTime.UtcNow > trip.Deadline)
        {
            StopAutopilot(false);
            return;
        }
        if (!trip.DriverModel.IsLoaded) return;
        try
        {
            if (trip.ReturnToDriver)
            {
                if (!Function.Call<bool>(Hash.IS_VEHICLE_SEAT_FREE, trip.Car.Handle, (int)trip.PlayerSeat, true))
                    throw new InvalidOperationException();
                trip.Player.SetIntoVehicle(trip.Car, trip.PlayerSeat);
                if (!IsPedInSeat(trip.Player, trip.Car, trip.PlayerSeat)) throw new InvalidOperationException();
            }
            if (!trip.Car.IsSeatFree(VehicleSeat.Driver)) throw new InvalidOperationException();
            trip.Driver = trip.Car.CreatePedOnSeat(VehicleSeat.Driver, trip.DriverModel);
            if (trip.Driver == null || !IsPedInSeat(trip.Driver, trip.Car, VehicleSeat.Driver))
                throw new InvalidOperationException();
            trip.Driver.IsPersistent = true;
            trip.Driver.IsVisible = false;
            trip.Driver.BlockPermanentEvents = true;
            trip.Car.IsEngineRunning = true;
            Function.Call(Hash.SET_DRIVER_ABILITY, trip.Driver.Handle, 1f);
            Function.Call(Hash.SET_DRIVER_AGGRESSIVENESS, trip.Driver.Handle, 0.05f);
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE, trip.Driver.Handle, trip.Car.Handle,
                trip.Destination.X, trip.Destination.Y, trip.Destination.Z, trip.Speed / 3.6f, AutopilotDrivingStyle, 6f);
            trip.Loading = false;
            TryShowDashboardRoute(trip);
            trip.DriverModel.MarkAsNoLongerNeeded();
            lastAutopilotTrip = trip.Id;
            Respond(trip.Id, true, "游戏自动驾驶已开启，目标速度 " + trip.Speed + " 公里每小时。挂断后会继续开。",
                trip.Id, "trip", "started");
        }
        catch (Exception)
        {
            StopAutopilot(false);
        }
    }

    private void StopAutopilot(bool brake, bool arrived = false)
    {
        var trip = autopilot;
        if (trip == null) return;
        autopilot = null;
        if (trip.DashboardRoute != null && trip.DashboardRoute.Exists()) trip.DashboardRoute.Delete();
        if (!trip.Loading)
        {
            finishedTrips[trip.Id] = arrived;
            finishedTripOrder.Enqueue(trip.Id);
            if (finishedTripOrder.Count > 32) finishedTrips.Remove(finishedTripOrder.Dequeue());
        }
        if (trip.Loading)
        {
            trip.DriverModel.MarkAsNoLongerNeeded();
            Respond(trip.Id, false, "自动驾驶未启动。请确认通话和车辆状态后再试一次。");
        }
        bool inCar = trip.Car.Exists() && trip.Player.Exists() && trip.Player.CurrentVehicle == trip.Car;
        if (trip.Driver != null && trip.Driver.Exists()) trip.Driver.Delete();
        if (!trip.Car.Exists()) return;
        ReleaseVehicleHalt(trip.Car);
        // Stop once without a timed halt, which would keep the player's controls blocked.
        if (brake && inCar && !trip.Loading) trip.Car.ForwardSpeed = 0f;
        if (inCar && (!trip.Loading || trip.ReturnToDriver))
            RestoreDriverSeat(trip.Car, trip.Player);
    }

    private static bool ReleaseVehicleHalt(Vehicle car)
    {
        if (!Function.Call<bool>(Hash.IS_VEHICLE_BEING_BROUGHT_TO_HALT, car.Handle)) return false;
        Function.Call(Hash.STOP_BRINGING_VEHICLE_TO_HALT, car.Handle);
        return !Function.Call<bool>(Hash.IS_VEHICLE_BEING_BROUGHT_TO_HALT, car.Handle);
    }

    private void RestoreDriverSeat(Vehicle car, Ped player)
    {
        if (!car.IsDriveable || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE)) return;
        driverHandoff = new DriverHandoff { Car = car, Player = player, Deadline = DateTime.UtcNow.AddSeconds(1.5) };
        FinishDriverHandoff(player);
    }

    private void FinishDriverHandoff(Ped player)
    {
        var handoff = driverHandoff;
        Vehicle car = handoff.Car;
        if (DateTime.UtcNow > handoff.Deadline || player != handoff.Player || !car.Exists() || !car.IsDriveable ||
            player.CurrentVehicle != car || Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE))
        {
            driverHandoff = null;
            return;
        }
        if (car.GetPedOnSeat(VehicleSeat.Driver) != player && car.IsSeatFree(VehicleSeat.Driver))
            player.SetIntoVehicle(car, VehicleSeat.Driver);
        if (car.GetPedOnSeat(VehicleSeat.Driver) == player)
            driverHandoff = null;
    }

    private string StopOrRecoverAutopilot(Ped player)
    {
        if (autopilot != null)
        {
            StopAutopilot(true);
            return driverHandoff == null ? "自动驾驶已关闭。" : "自动驾驶已关闭，正在交还驾驶座。";
        }
        var car = player.CurrentVehicle;
        if (car == null || !car.Exists()) return "自动驾驶未开启。";
        bool released = ReleaseVehicleHalt(car);
        if (!car.IsDriveable)
            return "自动驾驶未开启，但当前车辆无法行驶。";
        if (car.GetPedOnSeat(VehicleSeat.Driver) == player)
            return released ? "车辆的停车锁定已解除，可以手动驾驶。" : "自动驾驶未开启，你已经在驾驶座。";
        if (!car.IsSeatFree(VehicleSeat.Driver))
            return "自动驾驶未开启，驾驶座现在有人。";
        RestoreDriverSeat(car, player);
        return driverHandoff == null ? "已把你换到驾驶座。" : "正在把你换到驾驶座。";
    }

    private string ChangeAutopilotSpeed(int speed)
    {
        var trip = autopilot;
        if (trip == null || trip.Loading || trip.Driver == null || !trip.Driver.Exists())
            throw new ArgumentException("当前没有正在行驶的自动驾驶车辆。");
        Function.Call(Hash.SET_DRIVE_TASK_CRUISE_SPEED, trip.Driver.Handle, speed / 3.6f);
        trip.Speed = speed;
        return "自动驾驶目标速度已设为 " + speed + " 公里每小时。";
    }

    private void BeginAutopilotWait(string id, Command req)
    {
        string trip = req.trip_ref ?? lastAutopilotTrip;
        if (trip == null) throw new ArgumentException("请先启动自动驾驶，再等游戏确认到站。");
        int timeout = Number(req, 5, 300, 120);
        if (autopilotWait != null) throw new ArgumentException("已有到站等待。");
        if (!finishedTrips.ContainsKey(trip) && (autopilot == null || autopilot.Id != trip))
            throw new ArgumentException("找不到指定行程，可能已经失效。");
        autopilotWait = new TripWait {
            Request = id, Call = req.call, Trip = trip, Deadline = DateTime.UtcNow.AddSeconds(timeout)
        };
        UpdateAutopilotWait();
    }

    private void UpdateAutopilotWait()
    {
        var wait = autopilotWait;
        if (wait == null) return;
        if (wait.Call != null && wait.Call != call)
            FinishAutopilotWait(false, "通话结束，后续动作已取消。已开始的行程可继续。");
        else if (finishedTrips.TryGetValue(wait.Trip, out bool arrived))
        {
            if (!arrived) FinishAutopilotWait(false, "指定行程已中断，未确认到站。");
            else if (driverHandoff == null)
                FinishAutopilotWait(true, "游戏已确认这趟行程到达目的地并停稳。");
        }
        if (autopilotWait != null && DateTime.UtcNow >= wait.Deadline)
            FinishAutopilotWait(false, "等待到站超时，后续动作已取消。可查询行程状态。");
    }

    private void FinishAutopilotWait(bool ok, string message)
    {
        var wait = autopilotWait;
        if (wait == null) return;
        autopilotWait = null;
        Respond(wait.Request, ok, message, phase: ok ? "arrived" : null);
    }

    private string AutopilotStatus()
    {
        var trip = autopilot;
        if (trip == null || !trip.Car.Exists())
            return lastAutopilotTrip != null && finishedTrips.TryGetValue(lastAutopilotTrip, out bool arrived) && arrived
                ? "自动驾驶未开启。上一趟行程已到站停车。"
                : "自动驾驶未开启。";
        if (trip.Loading) return "自动驾驶正在载入。";
        float distance = (trip.Car.Position - trip.Destination).Length();
        return string.Format("自动驾驶中，车速 {0:0} 公里每小时，目标速度 {1}，距目的地直线约 {2:0} 米。",
            trip.Car.Speed * 3.6f, trip.Speed, distance);
    }
}
