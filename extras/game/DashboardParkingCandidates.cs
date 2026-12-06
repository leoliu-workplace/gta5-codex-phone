using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

internal readonly struct DashboardParkingHint
{
    internal readonly Vector3 Position;
    internal readonly float Heading;
    internal DashboardParkingHint(Vector3 position, float heading)
    {
        Position = position;
        Heading = heading;
    }
}

public sealed partial class GtaDouyinPhone
{
    private readonly List<DashboardParkingBay> parkingCandidates = new List<DashboardParkingBay>(Model3SceneProtocol.MaxParkingCandidates);
    private readonly Queue<DashboardParkingBay> parkingSurvey = new Queue<DashboardParkingBay>();
    private int parkingCandidateIndex = -1, parkingSurveyHints = -1;
    private bool parkingManual, parkingSurveyStarted;
    private Vector3 parkingSurveyOrigin;
    private DateTime nextParkingSurvey, nextSurveyRead;

    private void ClearParkingSurvey()
    {
        parkingCandidates.Clear();
        parkingSurvey.Clear();
        parkingSurveyHints = -1;
        parkingSurveyStarted = false;
        nextParkingSurvey = nextSurveyRead = DateTime.MinValue;
    }

    private void SelectParkingCandidate(int index, DateTime now)
    {
        if (parkingCandidates.Count == 0) return;
        parkingCandidateIndex = (index + parkingCandidates.Count) % parkingCandidates.Count;
        parkingBay = parkingCandidates[parkingCandidateIndex];
        parkingManual = false;
        if (parkingBay.Kind == Model3SceneProtocol.BayKind.Curb)
            parkingManeuver = Model3SceneProtocol.Maneuver.Parallel;
        else if (parkingManeuver == Model3SceneProtocol.Maneuver.Parallel)
            parkingManeuver = Model3SceneProtocol.Maneuver.Reverse;
        parkingFeedback = null;
        parkingNextScan = DateTime.MinValue;
        Log("Model 3 parking selected " + (parkingCandidateIndex + 1) + "/" + parkingCandidates.Count +
            " " + parkingBay.Kind + " " + parkingManeuver);
    }

    private void StartParkingSurvey(Vehicle car, DateTime now, bool keepSelection)
    {
        parkingSurvey.Clear();
        if (keepSelection)
        {
            parkingCandidateIndex = -1;
            parkingBay = null;
            parkingSelecting = false;
        }
        parkingCandidates.Clear();
        parkingSurveyStarted = true;
        parkingSurveyOrigin = car.Position;
        parkingSurveyHints = -1;
        nextSurveyRead = now.AddMilliseconds(450);
        nextParkingSurvey = now;
    }

    private void UpdateParkingSurvey(Vehicle car, DateTime now)
    {
        if (!realityParking)
        {
            if (parkingSurveyStarted) ClearParkingSurvey();
            return;
        }
        if (ParkingOperationActive || car.Speed > .7f) return;
        if (!parkingSurveyStarted || (car.Position - parkingSurveyOrigin).LengthSquared() > 5f)
            StartParkingSurvey(car, now, keepSelection: parkingCandidateIndex >= 0);
        if (now >= nextSurveyRead)
        {
            nextSurveyRead = now.AddMilliseconds(600);
            DashboardParkingHint[] hints = liveScene?.ReadParkingHints(car.Handle);
            if (parkingSurveyHints < 0 || (hints?.Length ?? 0) > parkingSurveyHints)
            {
                if (!parkingSelecting && (hints?.Length ?? 0) > 0)
                    parkingCandidates.RemoveAll(bay => bay.Kind == Model3SceneProtocol.BayKind.Open);
                parkingSurveyHints = hints?.Length ?? 0;
                QueueNearbyBays(car, hints ?? Array.Empty<DashboardParkingHint>());
            }
        }
        if (now < nextParkingSurvey) return;
        nextParkingSurvey = now.AddMilliseconds(50);
        if (parkingSurvey.Count == 0 || parkingCandidates.Count >= Model3SceneProtocol.MaxParkingCandidates) return;
        DashboardParkingBay bay = parkingSurvey.Dequeue();
        foreach (var saved in parkingCandidates)
            if (OverlappingSuggestions(bay, saved)) return;

        ValidateParkingBay(car, bay, bay.Center.Z + .50f);
        if (bay.Available)
        {
            parkingCandidates.Add(bay);
            Log(FormattableString.Invariant($"Model 3 parking candidate {parkingCandidates.Count} {bay.Kind} x={bay.Center.X:F2} y={bay.Center.Y:F2} hd={bay.Heading:F1} hints={parkingSurveyHints}"));
        }
    }

    private static bool OverlappingSuggestions(DashboardParkingBay first, DashboardParkingBay second)
    {
        Vector3 delta = first.Center - second.Center;
        bool Separates(Vector3 axis)
        {
            float Extent(DashboardParkingBay bay) =>
                Math.Abs(DashboardParkingBay.DotXY(axis, bay.Right)) * bay.HalfWidth +
                Math.Abs(DashboardParkingBay.DotXY(axis, bay.Forward)) * bay.HalfLength;
            return Math.Abs(DashboardParkingBay.DotXY(delta, axis)) >= Extent(first) + Extent(second) - .12f;
        }
        return !Separates(first.Right) && !Separates(first.Forward) &&
               !Separates(second.Right) && !Separates(second.Forward);
    }

    private void QueueNearbyBays(Vehicle car, DashboardParkingHint[] hints)
    {
        parkingSurvey.Clear();
        Vector3 origin = car.Position;
        var forward = DashboardParkingBay.Axes(car.Heading);
        var right = new Vector3(forward.Y, -forward.X, 0f);
        bool TryQueue(Vector3 at, float heading, Model3SceneProtocol.BayKind kind)
        {
            Vector3 offset = at - origin;
            float x = DashboardParkingBay.DotXY(offset, right), y = DashboardParkingBay.DotXY(offset, forward);
            if (Math.Abs(x) > 14f || y < -7f || y > 15f || Math.Abs(offset.Z) > 3f ||
                offset.LengthSquared() < 18.5f || offset.LengthSquared() > 322f) return false;
            var bay = CreateParkingBay(car, at, heading, kind);
            bay.Automatic = true;
            parkingSurvey.Enqueue(bay);
            return true;
        }

        using (var roadPoint = new OutputArgument())
        using (var roadBearing = new OutputArgument())
        {
            bool Road(Vector3 near, out Vector3 point, out float heading)
            {
                bool found = Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING,
                    near.X, near.Y, near.Z, roadPoint, roadBearing, 1, 3f, 0);
                point = found ? roadPoint.GetResult<Vector3>() : Vector3.Zero;
                heading = found ? roadBearing.GetResult<float>() : 0f;
                return found && Math.Abs(near.Z - point.Z) < 3f;
            }

            foreach (var hint in hints)
            {
                bool curb = Road(hint.Position, out Vector3 node, out float axis) &&
                    (node - hint.Position).LengthSquared() < 12f * 12f &&
                    Math.Abs(DashboardParkingBay.DotXY(DashboardParkingBay.Axes(axis), DashboardParkingBay.Axes(hint.Heading))) > .89f;
                if (parkingManeuver == Model3SceneProtocol.Maneuver.Parallel && !curb) continue;
                TryQueue(hint.Position, NearHeading(hint.Heading, car.Heading),
                    curb ? Model3SceneProtocol.BayKind.Curb : Model3SceneProtocol.BayKind.Marked);
            }

            foreach (int ahead in new[] { 7, -5, 12 })
            {
                Vector3 near = origin + forward * ahead;
                if (!Road(near, out Vector3 road, out float heading) || (road - near).LengthSquared() > 16f * 16f)
                    continue;
                heading = NearHeading(heading, car.Heading);
                Vector3 axis = DashboardParkingBay.Axes(heading);
                Vector3 across = new Vector3(axis.Y, -axis.X, 0f);
                foreach (int side in new[] { 1, -1 })
                {
                    for (float offset = 2f; offset <= 11f; offset += .65f)
                    {
                        Vector3 inner = road + across * (side * offset);
                        Vector3 outside = inner + across * (side * .65f);
                        if (!PointOnParkingRoad(car, inner) || PointOnParkingRoad(car, outside)) continue;
                        // Keep the full vehicle footprint on the asphalt side of the curb.
                        Vector3 curb = inner - across * (side * 1.45f);
                        if (PointOnParkingRoad(car, curb + axis * 2.65f) && PointOnParkingRoad(car, curb - axis * 2.65f))
                            TryQueue(curb, heading, Model3SceneProtocol.BayKind.Curb);
                        break;
                    }
                }
            }
        }

        if (parkingManeuver == Model3SceneProtocol.Maneuver.Parallel) return;
        foreach (float ahead in new[] { 7f, 11f, -5f })
            foreach (float across in new[] { 4f, -4f, 7f, -7f })
            {
                Vector3 at = origin + forward * ahead + right * across;
                if (PointOnParkingRoad(car, at)) continue;
                TryQueue(at, (car.Heading + (across > 0 ? 90f : 270f)) % 360f, Model3SceneProtocol.BayKind.Open);
            }
    }

    private static bool PointOnParkingRoad(Vehicle car, Vector3 at)
        => Function.Call<bool>(Hash.IS_POINT_ON_ROAD, at.X, at.Y, at.Z, car.Handle);

    private static float NearHeading(float candidate, float carHeading)
    {
        float heading = (candidate + 360f) % 360f;
        float difference = Math.Abs((heading - carHeading + 540f) % 360f - 180f);
        return difference > 90f ? (heading + 180f) % 360f : heading;
    }
}
