// The table's small painted sprites (pocket floors, contact shadows, the
// aim's lines, dots and arrow, the effects' rings and sparks), painted
// together as one job on the painter's thread at launch and uploaded on the
// main thread when the table is built. Painted one by one on the main thread
// they were a beat of a slow phone's launch for pictures nobody sees until
// the first shot.
using System.Collections.Generic;
using UnityEngine;

namespace Carrom.Game.Art
{
    public sealed class SpriteSheet
    {
        readonly Dictionary<string, Pixels> _painted = new Dictionary<string, Pixels>();

        /// <summary>Material tints that restore what a painter divided out of a sprite (Grade.Scale).</summary>
        public float PowerScale = 1f, ArrowScale = 1f;

        public void Add(string name, Pixels pixels) => _painted[name] = pixels;

        public bool Has(string name) => _painted.ContainsKey(name);

        /// <summary>Every sprite's mip chain, where the painter can build it. Any thread.</summary>
        public void BuildMips()
        {
            foreach (var px in _painted.Values)
                if (px.Mips == null && (px.Size & (px.Size - 1)) == 0) px.BuildMips();
        }

        /// <summary>Upload sprite <paramref name="name"/> as a texture of that name. Main thread.</summary>
        public Texture2D Texture(string name) => _painted.TryGetValue(name, out var px) ? px.ToTexture(name) : null;
    }
}
