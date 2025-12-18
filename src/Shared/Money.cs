namespace Shared;

/// <summary>
/// Утилиты для конвертации денежных сумм между рублями (API) и копейками (внутреннее хранение).
/// </summary>
public static class Money
{
    /// <summary>
    /// Конвертирует рубли в копейки с округлением до 2 знаков после запятой.
    /// </summary>
    public static long RubToCents(decimal rub)
    {
        if (rub < 0) throw new ArgumentOutOfRangeException(nameof(rub), "Amount must be non-negative.");
        var rounded = decimal.Round(rub, 2, MidpointRounding.AwayFromZero);
        return checked((long)(rounded * 100m));
    }

    /// <summary>
    /// Конвертирует копейки в рубли.
    /// </summary>
    public static decimal CentsToRub(long cents) => cents / 100m;
}


