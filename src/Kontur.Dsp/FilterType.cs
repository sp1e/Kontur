namespace Kontur.Dsp;

/// <summary>Band shapes. LowCut is a highpass and HighCut a lowpass - the names are the
/// musical ones the UI uses. Tilt is composed from two shelves, not a primitive.</summary>
public enum FilterType
{
    Bell,
    LowShelf,
    HighShelf,
    LowCut,
    HighCut,
    Notch,
    BandPass,
    Tilt,
    AllPass,
}
