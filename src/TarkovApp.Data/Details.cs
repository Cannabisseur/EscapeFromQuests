namespace TarkovApp.Data;

// What the data holds about a step besides its text, and what fails a quest (docs\CONTRACT.md, "Quest details").

/// <summary>
/// Something besides the step's text that decides whether it counts. <paramref name="Kind"/> is weapon, mods, wear,
/// notWear, distance, time, bodyPart, effect, exit, dogTag or durability; <paramref name="Items"/> is the full list
/// where the text sums one up.
/// </summary>
public sealed record Condition(string Kind, string Text, IReadOnlyList<Item> Items);

/// <summary>One number a built weapon has to reach: <paramref name="Compare"/> is "&gt;=" or "&lt;=".</summary>
public sealed record BuildSpec(string Name, string Compare, double Value);

/// <summary>
/// What a weapon build asks for: the weapon, the parts it must have, the kinds of part it must have one of, and
/// its numbers.
/// </summary>
public sealed record WeaponBuild(
    Item Weapon, IReadOnlyList<Item> Needs, IReadOnlyList<string> NeedsAnyOf, IReadOnlyList<BuildSpec> Specs);
