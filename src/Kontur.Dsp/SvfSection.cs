namespace Kontur.Dsp;

/// <summary>One second-order TPT state-variable section. A mutable struct holding only its two
/// integrator states, so a band's sections live inline in an array with no indirection and no
/// allocation.</summary>
public struct SvfSection
{
    private double _ic1eq;
    private double _ic2eq;

    public void Reset()
    {
        _ic1eq = 0.0;
        _ic2eq = 0.0;
    }

    public double Process(in SvfCoefficients c, double x)
    {
        double a1 = 1.0 / (1.0 + c.G * (c.G + c.K));
        double a2 = c.G * a1;
        double a3 = c.G * a2;

        double v3 = x - _ic2eq;
        double v1 = a1 * _ic1eq + a2 * v3;
        double v2 = _ic2eq + a2 * _ic1eq + a3 * v3;
        _ic1eq = 2.0 * v1 - _ic1eq;
        _ic2eq = 2.0 * v2 - _ic2eq;

        return c.M0 * x + c.M1 * v1 + c.M2 * v2;
    }
}
