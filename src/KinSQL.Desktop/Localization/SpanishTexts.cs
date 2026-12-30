using KinSQL.Core.Queries;
using KinSQL.Core.Sql;

namespace KinSQL.Desktop.Localization;

internal sealed class SpanishTexts : Texts
{
    protected override (string Group, string Decimal) Separators => (".", ",");

    public override string Engine => "Motor de base de datos";
    public override string Host => "Servidor";
    public override string Port => "Puerto";
    public override string User => "Usuario";
    public override string Password => "Contraseña";
    public override string Database => "Base de datos";
    public override string EncryptionVerified => "Cifrada, certificado verificado";
    public override string EncryptionRequired => "Cifrada";
    public override string EncryptionPreferred => "Cifrada si está disponible";
    public override string Connect => "Conectar";
    public override string Disconnect => "Desconectar";
    public override string Run => "Ejecutar";
    public override string Cancel => "Cancelar";

    public override string NotConnected => "Sin conexión";
    public override string Connecting => "Conectando…";
    public override string Connected => "Conectado";
    public override string InvalidPort => "El puerto no es válido.";
    public override string ReadOnly => "Solo lectura";
    public override string Encrypted => "cifrada";
    public override string NotEncrypted => "SIN CIFRAR";
    public override string ServerTooOld => "El servidor es demasiado antiguo para rechazar cambios. Se necesita MySQL 5.7, MariaDB 10.0 o PostgreSQL 12.";
    public override string ServerUnsafe => "El servidor no rechaza cambios en una transacción de solo lectura. No se estableció la conexión.";
    public override string CannotConnect(string reason) => $"No se pudo conectar: {reason}";

    public override string Running(long rows, TimeSpan elapsed) => $"Ejecutando…  {Number(rows)} filas  ·  {Seconds(elapsed)}";
    public override string Canceling(long rows, TimeSpan elapsed) => $"Cancelando…  {Number(rows)} filas  ·  {Seconds(elapsed)}";
    public override string Rows(long rows, TimeSpan elapsed) => $"{Number(rows)} filas en {Seconds(elapsed)}";

    public override string Outcome(QueryOutcome outcome, string rows, string error) => outcome switch
    {
        QueryOutcome.Complete => rows,
        QueryOutcome.Canceled => $"Cancelada. Resultado incompleto: {rows}",
        QueryOutcome.TooLarge => $"Se agotó el espacio para datos temporales. Resultado incompleto: {rows}",
        QueryOutcome.Unknown => $"Se perdió la conexión al cancelar. La consulta puede seguir en marcha en el servidor. Resultado incompleto: {rows}\n{error}",
        _ => $"Error: {error}\nResultado incompleto: {rows}",
    };

    public override string Refused(Refusal refusal) => refusal.Reason switch
    {
        RefusalReason.Empty => "No hay ninguna consulta que ejecutar.",
        RefusalReason.SeveralStatements => "Solo se puede ejecutar una consulta a la vez.",
        RefusalReason.ControlCharacters => "La consulta contiene caracteres de control.",
        RefusalReason.ExecutableComment => "La conexión es de solo lectura y no permite comentarios que el servidor ejecuta, como /*! … */.",
        RefusalReason.WritesFile => "La conexión es de solo lectura y no permite escribir archivos en el servidor.",
        RefusalReason.LocksRows => "La conexión es de solo lectura y no permite bloquear filas.",
        RefusalReason.HasEffects => $"La conexión es de solo lectura y no permite {refusal.Word}, que cambia el servidor.",
        _ => refusal.Word.Length > 0
            ? $"La conexión es de solo lectura y no permite {refusal.Word}."
            : "La conexión es de solo lectura y no permite esta instrucción.",
    };

    public override string Results => "Resultados";
    public override string ResultsSize(long rows, int columns) => $"{Number(rows)} filas, {columns} columnas";
    public override string Cell(long row, string column, string value) => $"Fila {row}, {column}: {value}";
}
