using System;

namespace Gfl2.Destroyer;

[Flags]
internal enum VoiceFacts : long
{
	None = 0L,
	Aged = 1L,
	Alcohol = 2L,
	Analgesic = 4L,
	Bitcoin = 8L,
	Board = 0x10L,
	Candy = 0x20L,
	Chip = 0x40L,
	Chocolate = 0x80L,
	Coffee = 0x100L,
	Coin = 0x200L,
	Condensed = 0x400L,
	Fog = 0x800L,
	Food = 0x1000L,
	GPU = 0x2000L,
	Gold = 0x4000L,
	Headshot = 0x8000L,
	Intel = 0x10000L,
	Kit = 0x20000L,
	LastMag = 0x40000L,
	Meat = 0x80000L,
	Medical = 0x100000L,
	NVG = 0x200000L,
	Night = 0x400000L,
	Rain = 0x800000L,
	Scanner = 0x1000000L,
	Spirit = 0x2000000L,
	Streak = 0x4000000L,
	Sweet = 0x8000000L,
	SyringeCase = 0x10000000L,
	Tea = 0x20000000L,
	Tech = 0x40000000L
}
