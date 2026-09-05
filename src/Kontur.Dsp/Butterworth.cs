using System;

namespace Kontur.Dsp;

/// <summary>Cut-filter slopes as cascaded Butterworth sections. A 96 dB/oct cut is order 16,
/// which is eight second-order sections.</summary>
public static class Butterworth
{
    public const int MaxSections = 8;

    private static readonly int[] ValidSlopes = { 6, 12, 18, 24, 36, 48, 72, 96 };

    public static bool IsValidSlope(int slopeDbPerOct)
    {
        for (int i = 0; i < ValidSlopes.Length; i++)
        {
            if (ValidSlopes[i] == slopeDbPerOct) return true;
        }
        return false;
    }

    public static int Order(int slopeDbPerOct) => slopeDbPerOct / 6;

    public static bool HasFirstOrderSection(int slopeDbPerOct) => Order(slopeDbPerOct) % 2 != 0;

    public static int BiquadSectionCount(int slopeDbPerOct) => Order(slopeDbPerOct) / 2;

    /// <summary>Fills the Q of each second-order section: Q_i = 1/(2 cos((2i+1)pi/(2n))).</summary>
    public static void FillQ(Span<double> destination, int slopeDbPerOct)
    {
        int n = Order(slopeDbPerOct);
        int count = n / 2;
        for (int i = 0; i < count; i++)
        {
            destination[i] = 1.0 / (2.0 * Math.Cos((2.0 * i + 1.0) * Math.PI / (2.0 * n)));
        }
    }
}
