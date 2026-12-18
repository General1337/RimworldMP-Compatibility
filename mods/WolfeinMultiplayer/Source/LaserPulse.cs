using Verse;

namespace WolfeinMultiplayer;

public sealed class LaserPulse : MoteDualAttached
{
    // Ancot shortens SolidTime on impact. Vanilla Alpha honors that override,
    // but EndOfLife uses the def's 999999 seconds. Expire at the end of the
    // actual fade so Multiplayer sends mote-end even to guests without the override.
    protected override bool EndOfLife =>
        AgeSecs >= def.mote.fadeInTime + SolidTime + def.mote.fadeOutTime;
}
