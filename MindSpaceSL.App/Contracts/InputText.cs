internal static class InputText
{
    public static string? Cut(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        value = value.Trim();
        return value[..Math.Min(value.Length, maxLength)];
    }
}
