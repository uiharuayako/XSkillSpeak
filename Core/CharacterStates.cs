namespace XSkillSpeak.Core;

public readonly record struct CharacterFacts(bool Swimming, bool Moving, bool Diving, bool Mounted,
    bool Flying, bool InWater, bool WatchingCutscene, bool InCombat, bool Dead, bool Crafting, bool WeaponDrawn);

public static class CharacterStates
{
    public static HashSet<string> Match(CharacterFacts f)
    {
        var states = new HashSet<string>();
        if (f.Swimming) states.Add((f.Moving ? PlayerState.Swimming : PlayerState.Floating).ToString());
        if (f.Diving) states.Add((f.Mounted ? PlayerState.FlyingUnderwater : PlayerState.Diving).ToString());
        if (f.Mounted && f.Flying) states.Add(PlayerState.FlyingInAir.ToString());
        if (f.Mounted && !f.Flying && !f.Diving) states.Add(PlayerState.MountedOnGround.ToString());
        if (f.InWater && !f.Diving && !f.Swimming) states.Add(PlayerState.WadingInWater.ToString());
        if (f.WatchingCutscene) states.Add(PlayerState.WatchingCutscene.ToString());
        if (f.InCombat) states.Add(PlayerState.InCombat.ToString());
        if (f.Dead) states.Add(PlayerState.Dead.ToString());
        if (f.Crafting) states.Add(PlayerState.Crafting.ToString());
        if (f.WeaponDrawn) states.Add(PlayerState.WeaponDrawn.ToString());
        return states;
    }
}
