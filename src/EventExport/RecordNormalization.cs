using System.Collections;
using System.Globalization;

internal static partial class EventExport
{
    private const int MaxNormalizedDepth = 8;
    private const int MaxNormalizedCollectionItems = 1_024;
    private const int MaxNormalizedByteArrayBytes = 4_096;
    private const int MaxNormalizedStringChars = 65_536;

    // JSON numbers are read as IEEE-754 doubles by most consumers, so integral values
    // beyond this magnitude are emitted as text to survive the round trip.
    internal const long MaxSafeInteger = 9_007_199_254_740_991;

    internal static object? NormalizeValue(object? value, int depth)
    {
        if (depth >= MaxNormalizedDepth)
        {
            return "<maximum normalization depth reached>";
        }

        return value switch
        {
            null => null,
            string text => NormalizeString(text),
            bool or byte or sbyte or short or ushort or int or uint or float or double => value,
            long or ulong or decimal => NormalizeIntegral(value),
            DateTime dateTime => dateTime.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            Guid guid => guid.ToString("D"),
            byte[] bytes => NormalizeBytes(bytes),
            IDictionary dictionary => NormalizeDictionary(dictionary, depth + 1),
            IEnumerable enumerable => NormalizeEnumerable(enumerable, depth + 1),
            _ => NormalizeString(value.ToString() ?? string.Empty)
        };
    }

    internal static object NormalizeIntegral(object value)
    {
        return value switch
        {
            long signed when signed > MaxSafeInteger => FormatWideInteger((ulong)signed),
            long signed when signed < -MaxSafeInteger => signed.ToString(CultureInfo.InvariantCulture),
            ulong unsigned when unsigned > MaxSafeInteger => FormatWideInteger(unsigned),
            decimal number when number > MaxSafeInteger || number < -MaxSafeInteger =>
                number.ToString(CultureInfo.InvariantCulture),
            _ => value
        };
    }

    // Fixed-width hex keeps lexicographic order equal to numeric order across the whole
    // unsigned 64-bit range; SQLite cannot do that with decimal text because CAST to
    // INTEGER saturates at 2^63-1, which every kernel address exceeds.
    internal static string FormatWideInteger(ulong value) =>
        "0x" + value.ToString("X16", CultureInfo.InvariantCulture);

    internal static string NormalizeString(string value)
    {
        if (value.Length <= MaxNormalizedStringChars)
        {
            return value;
        }

        var marker = $"<truncated; original chars={value.Length}>";
        var prefixLength = Math.Max(0, MaxNormalizedStringChars - marker.Length);
        return value[..prefixLength] + marker;
    }

    internal static string NormalizeBytes(byte[] bytes)
    {
        var length = Math.Min(bytes.Length, MaxNormalizedByteArrayBytes);
        var hex = Convert.ToHexString(bytes.AsSpan(0, length));
        return bytes.Length == length
            ? hex
            : $"{hex}<truncated; original bytes={bytes.Length}>";
    }

    internal static Dictionary<string, object?> NormalizeDictionary(IDictionary dictionary, int depth)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var sourceItemLimit = dictionary.Count > MaxNormalizedCollectionItems
            ? MaxNormalizedCollectionItems - 1
            : MaxNormalizedCollectionItems;
        var count = 0;
        foreach (DictionaryEntry entry in dictionary)
        {
            if (count >= sourceItemLimit)
            {
                break;
            }

            var key = NormalizeString(
                Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
            result[key] =
                NormalizeValue(entry.Value, depth);
            count++;
        }

        if (dictionary.Count > MaxNormalizedCollectionItems)
        {
            result["<truncated>"] =
                $"dictionary entries={dictionary.Count}; retained={MaxNormalizedCollectionItems - 1}";
        }

        return result;
    }

    internal static List<object?> NormalizeEnumerable(IEnumerable enumerable, int depth)
    {
        var result = new List<object?>();
        foreach (var item in enumerable)
        {
            if (result.Count >= MaxNormalizedCollectionItems)
            {
                result[^1] = $"<truncated; retained={MaxNormalizedCollectionItems - 1} items>";
                break;
            }

            result.Add(NormalizeValue(item, depth));
        }

        return result;
    }
}
