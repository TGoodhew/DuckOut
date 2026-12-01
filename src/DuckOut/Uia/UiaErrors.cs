namespace DuckOut.Uia;

internal static class UiaErrors
{
    /// <summary>
    /// Exceptions a UIA call can throw when Teams is busy, the element has gone stale or the window
    /// closed. These are expected and handled; anything else is a bug and propagates.
    /// </summary>
    public static bool IsUiaFailure(Exception ex) =>
        ex is System.Runtime.InteropServices.COMException
            or TimeoutException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException
            or FlaUI.Core.Exceptions.FlaUIException;
}
