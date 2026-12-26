using UnityEngine;

namespace JianXiu.Snow
{
    internal static class PowderContactMaterial
    {
        internal const float JoinDepth = .010f;
        // Projected microfacet normal limit, selected against five angles.
        internal const float VistaHorizon = .34f;

        // Canonical cyclic order preserves opposite-facing sheets.
        internal static Vector3Int OrientedFace(int a, int b, int c)
        {
            if (b < a && b < c) return new Vector3Int(b, c, a);
            if (c < a && c < b) return new Vector3Int(c, a, b);
            return new Vector3Int(a, b, c);
        }

        internal static Material Create(Material solid,bool partialShadows=false)
        {
            Shader shader = Resources.Load<Shader>("ContinuousSnow/PowderContactFilm");
            if (!shader || !shader.isSupported || !solid.HasProperty("_ContactJoin")) return null;
            var film = new Material(shader) { name = "薄雪接触层", enableInstancing = solid.enableInstancing };
            film.SetTexture("_Grains", solid.GetTexture("_Grains"));
            foreach (var key in new[] { "_UseState", "_WorldStream", "_Packed", "_Crust", "_Ice", "_LocalCrust" })
                film.SetFloat(key, solid.GetFloat(key));
            film.SetFloat("_ContactJoin", JoinDepth);
            solid.SetFloat("_ContactJoin", JoinDepth);
            solid.SetFloat("_PowderShadow",partialShadows?1f:0f);
            return film;
        }
    }
}