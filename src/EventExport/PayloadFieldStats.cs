
// Typing evidence accumulated per payload key. IntegerSafe stays true only while every
// present, non-empty value is an integral CLR type inside the safe domain; wide values
// have already normalized to text by this point, so they fail the type test naturally.
internal sealed class PayloadFieldStats
{
    public long EventCount { get; private set; }
    public long EmptyCount { get; private set; }
    private bool _sawIntegral;
    private bool _sawNonIntegral;

    // No evidence means not proven safe, so a field that is always empty reports 0.
    public bool IntegerSafe => _sawIntegral && !_sawNonIntegral;

    public void Observe(object? value)
    {
        EventCount++;

        if (value is null || (value is string text && text.Length == 0))
        {
            EmptyCount++;
            return;
        }

        if (IsSafeIntegral(value))
        {
            _sawIntegral = true;
        }
        else
        {
            _sawNonIntegral = true;
        }
    }

    private static bool IsSafeIntegral(object value) => value switch
    {
        sbyte or byte or short or ushort or int or uint => true,
        long signed => signed >= -EventExport.MaxSafeInteger && signed <= EventExport.MaxSafeInteger,
        ulong unsigned => unsigned <= (ulong)EventExport.MaxSafeInteger,
        _ => false
    };
}
