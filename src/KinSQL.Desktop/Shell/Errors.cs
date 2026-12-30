using KinSQL.Core.Connections;
using KinSQL.Desktop.Localization;
using KinSQL.Desktop.Ssh;

namespace KinSQL.Desktop.Shell;

internal static class Errors
{
    public static string Describe(Exception error)
    {
        if (error is UnsafeServerException unsafeServer) return unsafeServer.IsTooOld ? Texts.Current.ServerTooOld : Texts.Current.ServerUnsafe;
        if (error is QueryRefusedException refused) return Texts.Current.Refused(refused.Refusal);
        if (error is UnknownHostException unknown) return Texts.Current.HostNotTrusted(unknown.Key);
        if (error is ChangedHostException changed) return Texts.Current.HostChanged(changed.Key);
        if (error is TransactionLostException lost) return Texts.Current.LostTransaction(lost.State, lost.InnerException == null ? "" : lost.InnerException.Message);
        if (error is CommitFailedException failed) return Texts.Current.CommitFailed(failed.IsOpen, failed.Message);
        if (error is EditConflictException conflict) return Texts.Current.Conflict(conflict.Reason, conflict.Index + 1, conflict.Detail);
        if (error is System.Text.DecoderFallbackException) return Texts.Current.NotUtf8;
        if (error is OperationCanceledException) return Texts.Current.Stopped;
        if (error is NotUndoneException { InnerException: { } cause }) return Describe(cause);
        if (error is StateLostException) return Texts.Current.StateLost;
        var text = error.Message;
        for (var inner = error.InnerException; inner != null; inner = inner.InnerException)
        {
            if (!text.Contains(inner.Message)) text += $" ({inner.Message})";
        }
        return text;
    }
}
