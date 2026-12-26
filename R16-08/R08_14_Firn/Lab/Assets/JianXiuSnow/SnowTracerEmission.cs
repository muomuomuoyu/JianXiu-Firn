using System;

namespace JianXiu.Snow
{
    // Densities refer to represented fresh-snow volume, independently of flake sprite size.
    internal static class SnowTracerEmission
    {
        internal static float PerSecond(float snowfall, float authoredRate, float authoredInput,
            float parcelCm3, float baseArea, float inletArea, float depth, float slowFall,
            float lifetime, int capacity)
        {
            if (snowfall <= 0 || authoredRate <= 0 || capacity <= 0) return 0;
            double authored = (double)authoredRate * snowfall / Math.Max(1e-6f, authoredInput);
            if (parcelCm3 <= 0) return (float)authored;
            if (baseArea <= 0 || inletArea <= 0 || slowFall <= 0 || lifetime <= 0) return 0;

            // At ordinary weather rates, conserve visual samples per square metre
            // when the source expands upstream. Respect low authored emission settings.
            double calm = Math.Min(authoredRate, snowfall * (double)baseArea * 1e6 / parcelCm3);
            double demand = Math.Max(calm, authored) * inletArea / baseArea;
            // Falling from rest with linear drag takes at most H/v + v/g.
            // For a short emitter lifetime the lifetime itself limits occupancy.
            double residence = Math.Min(lifetime, (depth + .01) / slowFall + slowFall / 9.81);
            return (float)Math.Min(demand, capacity / Math.Max(.001, residence));
        }
    }
}
