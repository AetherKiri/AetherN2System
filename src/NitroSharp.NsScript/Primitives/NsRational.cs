namespace NitroSharp.NsScript;

public readonly struct NsRational(float numerator, float denominator, bool isDelta)
{
    public NsRational(float numerator, float denominator) : this(numerator, denominator, false) { }
    public float Numerator { get; } = numerator;
    public float Denominator { get; } = denominator;
    public bool IsDelta { get; } = isDelta;

    public NsRational Rebase(float newBase)
    {
        float newNumerator = Numerator * newBase / Denominator;
        return new NsRational(newNumerator, newBase, IsDelta);
    }

    public static implicit operator float(NsRational rational)
        => rational.Numerator / rational.Denominator;

    public override string ToString() => $"{Numerator} / {Denominator}";
}
