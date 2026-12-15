using System.Text.Json.Serialization;

namespace CalradiaAI.GameData.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TroopKind
{
    CombatTroop = 0,
    Hero = 1,
    Template = 2,
    NonCombat = 3,
    Obsolete = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TroopRole
{
    Unknown = 0,
    Infantry = 1,
    Archer = 2,
    Crossbowman = 3,
    Cavalry = 4,
    HorseArcher = 5,
    MountedCrossbowman = 6,
    Special = 7
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EquipmentCategory
{
    Battle = 0,
    Civilian = 1,
    Stealth = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}
