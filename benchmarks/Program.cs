using System.Globalization;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length > 0 && args[0] == "--gate") return GateRunner.Run(args);
if (args.Length > 0 && args[0] == "--frames") return FrameHarness.Run(args);
var mode = args.Length > 0 ? args[0] : "";
if (mode == "--floor") return FloorProbes.Run(args);
if (mode == "--place")
{
    Verification.PlaceProfile();
    return 0;
}

if (mode == "--daily")
{
    Verification.Daily();
    return 0;
}

if (mode == "--batch") return Verification.SourceBatchTiming();
if (mode == "--sync") return Verification.SyncTransformTiming();
if (mode == "--stages") return Verification.StageTiming();
if (mode == "--sweep") return Verification.SweepProfile();
if (mode == "--view") return ViewTiming.Run();
if (mode == "--splat") return SplatTiming.Run();
if (mode == "--area") return AreaTiming.Run();
if (mode == "--kinds") return KindTiming.Run();
if (mode == "--changed") return ChangedTiming.Run();
if (mode == "--region") return RegionTiming.Run();
if (mode == "--source-storage") return SourceStorageTiming.Run();
if (mode == "--studio-point") return StudioPointTiming.Run(args);
if (mode == "--spread") return SpreadTiming.Run();
if (mode == "--order") return OrderTiming.Run();
var result = Verification.Run();
if (mode is "" or "--verify")
{
    result |= FloorProbes.Receipts();
    result |= FrameReceipts.Run(Console.Out) == 0 ? 0 : 1;
}

if (mode == "--timing") Verification.Timing();
if (mode == "--compare") Verification.Compare();
if (mode == "--crowd") Verification.CrowdTiming();
return result;
