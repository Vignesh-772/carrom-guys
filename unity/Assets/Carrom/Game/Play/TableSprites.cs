// Every small sprite the table and its effects use, painted as one job on
// the painter's thread when the table is built (BoardView.BuildSteps). Kept
// apart from BoardView, whose statics are engine calls: the painter's thread
// may only run pure managed code.
using Carrom.Game.Art;
using Carrom.Game.Effects;

namespace Carrom.Game.Play
{
    public static class TableSprites
    {
        /// <summary>
        /// Paint them all. <paramref name="graded"/>: the grade in force when they were asked
        /// for (the power ring and the shot arrow are painted for it). Any thread.
        /// </summary>
        public static SpriteSheet Paint(bool graded)
        {
            var sheet = new SpriteSheet();
            sheet.Add("PocketFloor", ProceduralTextures.PocketNet(256));
            sheet.Add("ContactShadow", ProceduralTextures.ContactShadow(128, 0.58f, 236));
            sheet.Add("TurnHalo", ProceduralTextures.TurnHalo(256));
            sheet.Add("SoftLine", ProceduralTextures.SoftLine(64));
            sheet.Add("GlowLine", ProceduralTextures.Ribbon(64, 4f, along: false));
            sheet.Add("Dot", ProceduralTextures.Dot(64));
            sheet.Add("PowerGradient", ProceduralTextures.PowerGradient(64, graded, out sheet.PowerScale));
            sheet.Add("ShotArrow", ProceduralTextures.AimArrow(128, 32, graded, out sheet.ArrowScale));
            Fx.PaintSprites(sheet);
            sheet.BuildMips();
            return sheet;
        }
    }
}
