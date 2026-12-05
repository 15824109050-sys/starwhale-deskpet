namespace StarWhaleDeskPet.Core;

public enum PetCharacterId
{
    Whale = 0,
    Astra = 1
}

public enum StageMode
{
    Single = 0,
    Duo = 1
}

public enum CharacterExpression
{
    Normal = 0,
    Focused = 1,
    Sweat = 2,
    Petted = 3,
    Sleep = 4,
    Startled = 5,
    Smug = 6,
    Cheer = 7
}

public enum CharacterActivity
{
    Entrance = 0,
    Idle = 1,
    Typing = 2,
    IdleAction = 3,
    LongIdle = 4,
    Sleep = 5,
    Startled = 6,
    HandoverOut = 7,
    HandoverIn = 8,
    Farewell = 9,
    SideCompanion = 10
}

public enum IdleActionKind
{
    None = 0,
    LookAround = 1,
    KnockGlass = 2,
    StretchAndSway = 3,
    HappyHop = 4,
    SipMilkTea = 5
}

public enum HitZoneType
{
    None = 0,
    DragBody = 1,
    PetHead = 2,
    PokeCheek = 3,
    TouchTailOrEar = 4,
    Keyboard = 5,
    CompanionHead = 6,
    CompanionBody = 7
}

public enum InputZoneKind
{
    LeftKeys = 0,
    RightKeys = 1,
    CenterKeys = 2,
    MouseMove = 3,
    MouseClick = 4
}
