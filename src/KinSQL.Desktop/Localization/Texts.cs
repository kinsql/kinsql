using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Ssh;
using KinSQL.Desktop.Storage;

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
    public abstract string EncryptionLabel { get; }
    public abstract string HostNeeded { get; }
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

    public abstract string NothingHere { get; }
    public abstract string ChooseConnection { get; }
    public abstract string NewConnection { get; }
    public abstract string EditConnection { get; }
    public abstract string ConnectionName { get; }
    public abstract string Environment { get; }
    public abstract string Development { get; }
    public abstract string Staging { get; }
    public abstract string Production { get; }
    public abstract string DatabaseFile { get; }
    public abstract string Browse { get; }
    public abstract string Save { get; }
    public abstract string GoBack { get; }
    public abstract string Edit { get; }
    public abstract string Delete { get; }
    public abstract string Replace { get; }
    public abstract string NameNeeded { get; }
    public abstract string DatabaseNeeded { get; }
    public abstract string NewQuery { get; }
    public abstract string ViewRows { get; }
    public abstract string CopyName { get; }
    public abstract string Refresh { get; }
    public abstract string Filter { get; }
    public abstract string Explorer { get; }
    public abstract string Saved { get; }
    public abstract string History { get; }
    public abstract string Search { get; }
    public abstract string ClearHistory { get; }
    public abstract string ClearHistoryQuestion { get; }
    public abstract string RunAll { get; }
    public abstract string SaveQuery { get; }
    public abstract string OpenFile { get; }
    public abstract string CloseTab { get; }
    public abstract string CloseRunningTab { get; }
    public abstract string DefaultSchema { get; }
    public abstract string NoConnection { get; }
    public abstract string NoTabs { get; }
    public abstract string FindText { get; }
    public abstract string NewerData { get; }
    public abstract string OtherWindow { get; }
    public abstract string CannotUseData(string reason);
    public abstract string CannotSave(string reason);
    public abstract string CannotOpenFile(string reason);
    public abstract string FileTooLarge { get; }
    public abstract string QueryTitle(int number);
    public abstract string DeleteConnection(string name);
    public abstract string DeleteQuery(string name);
    public abstract string ReplaceQuery(string name);
    public abstract string ConnectTo(string name);
    public abstract string NoMatches { get; }
    public abstract string SavePassword { get; }
    public abstract string NoStore { get; }
    public abstract string Trust { get; }
    public abstract string ForgetHosts { get; }
    public abstract string ForgetHostsQuestion { get; }
    public abstract string SshTunnel { get; }
    public abstract string UseSsh { get; }
    public abstract string UseJump { get; }
    public abstract string SshLoginLabel { get; }
    public abstract string SshKey { get; }
    public abstract string SshAgent { get; }
    public abstract string Certificates { get; }
    public abstract string AuthorityFile { get; }
    public abstract string CertificateFile { get; }
    public abstract string CertificateKeyFile { get; }
    public abstract string SshIncomplete { get; }
    public abstract string CertificateIncomplete { get; }
    public abstract string FileMissing(string file);
    public abstract string PasswordOf(string who);
    public abstract string PassphraseOf(string file);
    public abstract string TrustQuestion(HostKey key);
    public abstract string HostNotTrusted(HostKey key);
    public abstract string HostChanged(HostKey key);
    public abstract string Kind(SuggestionKind kind);

    protected string Number(long value) =>
        value.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = Separators.Group });

    protected string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.0", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = Separators.Decimal }) + " s";

    public string Name(DatabaseEnvironment environment) => environment switch
    {
        DatabaseEnvironment.Production => Production,
        DatabaseEnvironment.Staging => Staging,
        _ => Development,
    };
}
