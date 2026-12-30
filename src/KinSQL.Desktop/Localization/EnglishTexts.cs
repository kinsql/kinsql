using KinSQL.Core.Queries;
using KinSQL.Core.Sql;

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
}
