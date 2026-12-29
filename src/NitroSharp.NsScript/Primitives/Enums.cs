namespace NitroSharp.NsScript;

public enum MouseState
{
    Invalid,
    Normal,
    Over,
    Down,
    Leave
}

public enum NsEntityAction
{
    Lock,
    Unlock,
    DestroyWhenIdle,
    Disable,
    Enable,
    Start,
    Stop,

    EnableFiltering,
    SetAdditiveBlend,
    SetReverseSubtractiveBlend,
    SetMultiplicativeBlend,

    Play,
    Pause,
    Resume,

    NoTextAnimation,

    Other,
    Passive,
    UseHandCursor,
    UseArrowCursor,
    HideWithText,
    BacklogPreviousPage,
    BacklogNextPage,
    BacklogPreviousLine,
    BacklogNextLine,
    NoBacklog,
    NoWaitIcon,
    SetNormalBlend,
    CompulsorySuspend,
    EntrustSuspend
}

public enum NsEaseFunction
{
    Linear = 0,
    QuadraticEaseIn,
    CubicEaseIn,
    QuarticEaseIn,
    QuadraticEaseOut,
    CubicEaseOut,
    QuarticEaseOut,
    SineEaseIn,
    SineEaseOut,
    SineEaseInOut,
    SineEaseOutIn
}

public enum NsAudioKind
{
    BackgroundMusic,
    SoundEffect,
    Voice
}

public enum NsTone : byte { None, Monochrome, Sepia, NegaPosi, KitanoBlue }

public enum NsVoiceAction
{
    Play,
    Stop
}

public enum NsScrollDirection
{
    Vertical,
    Horizontal
}

public enum NsOutlineOffset
{
    Unspecified,
    Center,
    Left,
    Top,
    TopLeft,
    TopRight,
    Right,
    BottomLeft,
    BottomRight,
    Bottom
}

public enum NsFocusDirection
{
    Left,
    Up,
    Right,
    Down
}

public enum XboxTrigger
{
    Unknown,
    Left,
    Right
}
