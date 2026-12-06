using System;
using System.IO.MemoryMappedFiles;
using System.Threading;

internal static class Model3SceneProtocol
{
    internal const int Width = 512, Height = 320, AtlasSize = 768, PixelBytes = AtlasSize * AtlasSize * 4;
    internal const float ScreenLeft = .048f, ScreenTop = .046f, ScreenWidth = .902f, ScreenHeight = .873f;
    internal const int MaxVehicles = 13, VehicleStride = 44, Vehicles = 96;
    internal const int StandbyOffset = 84, VoicePhaseOffset = 88;
    internal const int HeadLightsOn = 16, HighBeamsOn = 32;
    internal const int MaxRoutePoints = 56, Route = Vehicles + MaxVehicles * VehicleStride;
    internal const int Display = Route + MaxRoutePoints * 24;
    internal const int ParkingCandidates = Display + 416;
    internal const int MaxParkingCandidates = 6, BayStride = 28;
    internal const int StateBytes = ParkingCandidates + 8 + MaxParkingCandidates * BayStride;
    internal const int FrameModeOffset = FrameHeader + PixelBytes + 4;
    internal const int FrameTurnOffset = FrameModeOffset + 4;
    internal const int FrameFlagsOffset = FrameTurnOffset + 4;
    internal enum ViewMode { Road, Parking }
    internal enum VoicePhase { Idle, Connecting, Listening, Working, Speaking, Error }
    internal enum Turn { None, Left, Right, UTurn }
    internal enum Drive { Manual, Starting, Assisted, Handoff }
    internal enum Park { Observe, Select, Moving, Complete, Cancelled }
    internal enum Maneuver { Forward, Reverse, Parallel }
    internal const int FrameHeader = 32;
    internal const int FrameOwnerOffset = 28;
    internal const int FrameWorkerOffset = FrameHeader + PixelBytes;
    internal const int FrameParkingHints = FrameFlagsOffset + 4;
    internal const int MaxParkingHints = 24, ParkingHintStride = 16;
    internal const int FrameMapBytes = FrameParkingHints + 4 + MaxParkingHints * ParkingHintStride;
    internal enum BayKind { Open, Marked, Curb }

    internal static string StartupKey(int gamePid) => @"Local\GtaModel3StartupV6_" + gamePid;

    internal static void Write(MemoryMappedViewAccessor view, ref int sequence, int offset, byte[] bytes,
        Action writeMetadata = null)
    {
        int writing = unchecked(sequence + 1);
        view.Write(0, writing);
        Thread.MemoryBarrier();
        view.WriteArray(offset, bytes, 0, bytes.Length);
        writeMetadata?.Invoke();
        Thread.MemoryBarrier();
        sequence = unchecked(writing + 1);
        view.Write(0, sequence);
    }

    internal static bool Read(MemoryMappedViewAccessor view, int offset, byte[] bytes, ref int lastSequence)
    {
        int sequence = view.ReadInt32(0);
        if (sequence == lastSequence || (sequence & 1) != 0) return false;
        Thread.MemoryBarrier();
        view.ReadArray(offset, bytes, 0, bytes.Length);
        Thread.MemoryBarrier();
        if (view.ReadInt32(0) != sequence) return false;
        lastSequence = sequence;
        return true;
    }
}
