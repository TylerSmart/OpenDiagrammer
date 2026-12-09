using App.Core.Exceptions;
using YDotNet.Document;

namespace App.Core.Boards;

public interface ICrdtMergeService
{
    byte[] MergeUpdate(byte[]? baseState, byte[] update);
}

public sealed class YDotNetCrdtMergeService : ICrdtMergeService
{
    private const int MaxCrdtStateBytes = 5 * 1024 * 1024;

    public byte[] MergeUpdate(byte[]? baseState, byte[] update)
    {
        if (update is null || update.Length == 0)
        {
            return baseState ?? [];
        }

        if (update.Length > MaxCrdtStateBytes)
        {
            throw new DomainValidationException("CRDT update exceeds maximum allowed size.");
        }

        try
        {
            using var doc = new Doc();
            using var tx = doc.WriteTransaction();
            if (tx is null)
            {
                return update;
            }

            if (baseState is not null && baseState.Length > 0)
            {
                tx.ApplyV1(baseState);
            }

            tx.ApplyV1(update);

            return tx.StateDiffV1([0]) ?? [];
        }
        catch (DomainValidationException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new DomainValidationException("Invalid CRDT update payload.");
        }
    }
}
