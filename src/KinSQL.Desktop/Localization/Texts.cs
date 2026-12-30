using KinSQL.Core.Queries;
using KinSQL.Core.Sql;

namespace KinSQL.Desktop.Localization;

/// <summary>
/// Every text of the interface. A language is a class that implements all of
/// them, so a translation that is missing does not compile.
/// </summary>
public abstract class Texts
{
    public static Texts Current { get; } = SystemLanguage.IsSpanish() ? new SpanishTexts() : new EnglishTexts();

    /// <summary>For thousands and decimals in the interface. Values of the database are never changed.</summary>
    protected abstract (string Group, string Decimal) Separators { get; }

    public abstract string Engine { get; }
    public abstract string Host { get; }
    public abstract string Port { get; }
    public abstract string User { get; }
    public abstract string Password { get; }
    public abstract string Database { get; }
    public abstract string EncryptionVerified { get; }
    public abstract string EncryptionRequired { get; }
    public abstract string EncryptionPreferred { get; }
    public abstract string Connect { get; }
    public abstract string Disconnect { get; }
    public abstract string Run { get; }
    public abstract string Cancel { get; }

    public abstract string NotConnected { get; }
    public abstract string Connecting { get; }
    public abstract string Connected { get; }
    public abstract string InvalidPort { get; }
    public abstract string ReadOnly { get; }
    public abstract string Encrypted { get; }
    public abstract string NotEncrypted { get; }
    public abstract string ServerTooOld { get; }
    public abstract string ServerUnsafe { get; }
    public abstract string CannotConnect(string reason);

    public abstract string Running(long rows, TimeSpan elapsed);
    public abstract string Canceling(long rows, TimeSpan elapsed);
    public abstract string Rows(long rows, TimeSpan elapsed);
    public abstract string Outcome(QueryOutcome outcome, string rows, string error);
    public abstract string Refused(Refusal refusal);

    public abstract string Results { get; }
    public abstract string ResultsSize(long rows, int columns);
    public abstract string Cell(long row, string column, string value);

    protected string Number(long value) =>
        value.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = Separators.Group });

    protected string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.0", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal }) + " s";
}
