using Unity.Profiling;

namespace TianJian.SnowLabV3
{
    internal static class SnowProfiling
    {
        internal static readonly ProfilerMarker Stamp = new ProfilerMarker("SnowLab.SoleAndCompression");
        internal static readonly ProfilerMarker Upload = new ProfilerMarker("SnowLab.SurfaceNormalsAndUpload");
        internal static readonly ProfilerMarker Limbs = new ProfilerMarker("SnowLab.BranchesAndFall");
        internal static readonly ProfilerMarker Fall = new ProfilerMarker("SnowLab.FallingSnowPhysics");
        internal static readonly ProfilerMarker Spray = new ProfilerMarker("SnowLab.BootSpray");
    }
}
