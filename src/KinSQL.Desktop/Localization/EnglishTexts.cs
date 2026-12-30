using KinSQL.Core.Queries;
using KinSQL.Core.Sql;
using KinSQL.Desktop.Editor;
using KinSQL.Desktop.Ssh;

namespace KinSQL.Desktop.Localization;

internal sealed class EnglishTexts : Texts
{
    protected override (string Group, string Decimal) Separators => (",", ".");

    public override string Engine => "Database engine";
    public override string Host => "Host";
    public override string Port => "Port";
    public override string User => "User";
    public override string Password => "Password";
    public override string Database => "Database";
    public override string EncryptionVerified => "Encrypted, certificate verified";
    public override string EncryptionRequired => "Encrypted";
    public override string EncryptionPreferred => "Encrypted if available";
    public override string Connect => "Connect";
    public override string EncryptionLabel => "Encryption";
    public override string HostNeeded => "The host is needed.";
    public override string Disconnect => "Disconnect";
    public override string Run => "Run";
    public override string Cancel => "Cancel";

    public override string NotConnected => "Not connected";
    public override string Connecting => "Connecting…";
    public override string Connected => "Connected";
    public override string InvalidPort => "The port is not valid.";
    public override string ReadOnly => "Read-only";
    public override string Encrypted => "encrypted";
    public override string NotEncrypted => "NOT ENCRYPTED";
    public override string ServerTooOld => "The server is too old to refuse changes. MySQL 5.7, MariaDB 10.0 or PostgreSQL 12 is needed.";
    public override string ServerUnsafe => "The server does not refuse changes in a read-only transaction. No connection was made.";
    public override string CannotConnect(string reason) => $"Cannot connect: {reason}";

    public override string Running(long rows, TimeSpan elapsed) => $"Running…  {Number(rows)} rows  ·  {Seconds(elapsed)}";
    public override string Canceling(long rows, TimeSpan elapsed) => $"Canceling…  {Number(rows)} rows  ·  {Seconds(elapsed)}";
    public override string Rows(long rows, TimeSpan elapsed) => $"{Number(rows)} rows in {Seconds(elapsed)}";

    public override string Outcome(QueryOutcome outcome, string rows, string error) => outcome switch
    {
        QueryOutcome.Complete => rows,
        QueryOutcome.Canceled => $"Canceled. Incomplete result: {rows}",
        QueryOutcome.TooLarge => $"The space for temporary data ran out. Incomplete result: {rows}",
        QueryOutcome.Unknown => $"The connection was lost while canceling. The query may still be running in the server. Incomplete result: {rows}\n{error}",
        _ => $"Error: {error}\nIncomplete result: {rows}",
    };

    public override string Refused(Refusal refusal) => refusal.Reason switch
    {
        RefusalReason.Empty => "There is no query to run.",
        RefusalReason.SeveralStatements => "Only one query can run at a time.",
        RefusalReason.ControlCharacters => "The query has control characters.",
        RefusalReason.ExecutableComment => "The connection is read-only and does not allow comments that the server runs, like /*! … */.",
        RefusalReason.WritesFile => "The connection is read-only and does not allow writing files in the server.",
        RefusalReason.LocksRows => "The connection is read-only and does not allow locking rows.",
        RefusalReason.HasEffects => $"The connection is read-only and does not allow {refusal.Word}, which changes the server.",
        _ => refusal.Word.Length > 0
            ? $"The connection is read-only and does not allow {refusal.Word}."
            : "The connection is read-only and does not allow this statement.",
    };

    public override string Results => "Results";
    public override string ResultsSize(long rows, int columns) => $"{Number(rows)} rows, {columns} columns";
    public override string Cell(long row, string column, string value) => $"Row {row}, {column}: {value}";

    public override string NothingHere => "Nothing here";
    public override string ChooseConnection => "Choose a connection for this tab.";
    public override string NewConnection => "New connection";
    public override string EditConnection => "Edit connection";
    public override string ConnectionName => "Name";
    public override string Environment => "Environment";
    public override string Development => "Development";
    public override string Staging => "Staging";
    public override string Production => "Production";
    public override string DatabaseFile => "Database file";
    public override string Browse => "Browse…";
    public override string Save => "Save";
    public override string GoBack => "Cancel";
    public override string Edit => "Edit…";
    public override string Delete => "Delete";
    public override string Replace => "Replace";
    public override string NameNeeded => "A name is needed.";
    public override string DatabaseNeeded => "The database file is needed.";
    public override string NewQuery => "New query";
    public override string ViewRows => "View rows";
    public override string CopyName => "Copy name";
    public override string Refresh => "Refresh";
    public override string Filter => "Filter tables";
    public override string Explorer => "Explorer";
    public override string Saved => "Saved";
    public override string History => "History";
    public override string Search => "Search";
    public override string ClearHistory => "Clear history";
    public override string ClearHistoryQuestion => "The whole history will be deleted.";
    public override string RunAll => "Run all";
    public override string SaveQuery => "Save query";
    public override string OpenFile => "Open file…";
    public override string CloseTab => "Close tab";
    public override string CloseRunningTab => "A query is still running in this tab. It will be canceled.";
    public override string DefaultSchema => "Default schema";
    public override string NoConnection => "No connection";
    public override string NoTabs => "No open queries";
    public override string FindText => "Find";
    public override string NewerData => "The local data was made by a later version of KinSQL. Tabs, history and connections are not saved.";
    public override string OtherWindow => "Another KinSQL is open. The tabs of this window are not saved.";
    public override string CannotUseData(string reason) => $"The local data cannot be used, so nothing is saved: {reason}";
    public override string CannotSave(string reason) => $"Cannot save the local data: {reason}";
    public override string CannotOpenFile(string reason) => $"Cannot open the file: {reason}";
    public override string FileTooLarge => "it is too large to edit.";
    public override string QueryTitle(int number) => $"Query {number}";
    public override string DeleteConnection(string name) => $"The connection {name} will be deleted from KinSQL. The database does not change.";
    public override string DeleteQuery(string name) => $"The saved query {name} will be deleted.";
    public override string ReplaceQuery(string name) => $"There is already a saved query with the name {name}.";
    public override string ConnectTo(string name) => $"Connect to {name}";
    public override string NoMatches => "No results";

    public override string SavePassword => "Save in the password store of the system";
    public override string NoStore => "This system has no password store, so passwords are asked for each time.";
    public override string Trust => "Trust";
    public override string ForgetHosts => "Forget SSH servers";
    public override string ForgetHostsQuestion => "The keys of the SSH servers of this connection will be forgotten. The next time, each server has to be accepted again.";
    public override string SshTunnel => "SSH tunnel";
    public override string UseSsh => "Connect through an SSH server";
    public override string UseJump => "Reach it through another SSH server first";
    public override string SshLoginLabel => "Sign in with";
    public override string SshKey => "Key file";
    public override string SshAgent => "SSH agent";
    public override string Certificates => "Certificates";
    public override string AuthorityFile => "Certificate of the authority (PEM)";
    public override string CertificateFile => "Certificate of the user (PEM)";
    public override string CertificateKeyFile => "Key of that certificate (PEM)";
    public override string SshIncomplete => "The SSH server needs a host, a valid port, a user and, to sign in with a key, its file.";
    public override string CertificateIncomplete => "A certificate of the user needs its key, and the key needs its certificate.";
    public override string FileMissing(string file) => $"There is no file {file}";
    public override string PasswordOf(string who) => $"Password of {who}";
    public override string PassphraseOf(string file) => $"Passphrase of the key {file}";
    public override string TrustQuestion(HostKey key) => $"The SSH server {key.Host}:{key.Port} is not known.\n\n{key.Type}\n{key.Fingerprint}\n\nCompare it with the one that the administrator gives. If it is different, somebody could be reading the connection.";
    public override string HostNotTrusted(HostKey key) => $"The SSH server {key.Host} was not accepted.";
    public override string HostChanged(HostKey key) => $"THE KEY OF THE SSH SERVER {key.Host} HAS CHANGED. Somebody could be in the middle of the connection, so it was not made. New key: {key.Fingerprint}. If the administrator confirms the change, use Forget SSH servers, or correct the known_hosts file of OpenSSH.";
    public override string Kind(SuggestionKind kind) => kind switch
    {
        SuggestionKind.Table => "table",
        SuggestionKind.View => "view",
        SuggestionKind.Schema => "schema",
        SuggestionKind.Alias => "table",
        SuggestionKind.Function => "function",
        _ => "",
    };
}
