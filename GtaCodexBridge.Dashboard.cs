using GTA;
using GTA.Native;

public sealed partial class GtaCodexBridge
{
    private static readonly int DashboardModel3 = new Model("24model3").Hash;

    private object DashboardTripState()
    {
        if (autopilot is AutopilotTrip trip && trip.Car.Exists() && trip.Car.Model.Hash == DashboardModel3)
            return new {
                car = trip.Car.Handle, mode = trip.Loading ? "starting" : "active",
                reference = trip.Id, speed = trip.Speed,
                x = trip.Destination.X, y = trip.Destination.Y, z = trip.Destination.Z,
                gps_blip = trip.DashboardRoute != null && trip.DashboardRoute.Exists() ? trip.DashboardRoute.Handle : 0
            };
        if (driverHandoff is DriverHandoff handoff && handoff.Car.Exists() && handoff.Car.Model.Hash == DashboardModel3)
            return new { car = handoff.Car.Handle, mode = "handoff" };
        return null;
    }

    private static void TryShowDashboardRoute(AutopilotTrip trip)
    {
        if (trip.Car.Model.Hash != DashboardModel3 || Function.Call<bool>(Hash.IS_WAYPOINT_ACTIVE) ||
            Function.Call<bool>(Hash.GET_GPS_BLIP_ROUTE_FOUND) || Function.Call<bool>(Hash.GET_MISSION_FLAG))
            return;
        Blip route = World.CreateBlip(trip.Destination);
        if (route == null || !route.Exists()) return;
        trip.DashboardRoute = route;
        route.Name = "Codex GPS";
        route.ShowRoute = true;
    }
}
