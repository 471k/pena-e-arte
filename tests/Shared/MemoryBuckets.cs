using System.Security.Cryptography;
using NSubstitute;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Tests.Shared;

/// <summary>FakeStorage plus two buckets that really hold bytes: copies, deletes, listings and checksums work on them.</summary>
public sealed class MemoryBuckets
{
    private readonly Dictionary<(StorageBucket Bucket, string Key), byte[]> _objects = [];

    public MemoryBuckets()
    {
        R2 = FakeStorage.Create();
        R2.HeadAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => Find(c) is { } bytes ? new R2ObjectStat(bytes.Length, null) : null);
        R2.GetChecksumAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => Find(c) is { } bytes ? new R2ObjectChecksum(bytes.Length, Convert.ToHexString(SHA256.HashData(bytes))) : null);
        R2.ListByPrefixAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => List(c.Arg<StorageBucket>(), c.Arg<string>()));
        R2.ListAllExceptAsync(Arg.Any<StorageBucket>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(c => List(c.Arg<StorageBucket>(), string.Empty));
        R2.When(r => r.DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => _objects.Remove((c.Arg<StorageBucket>(), c.Arg<string>())));
        R2.When(r => r.CopyBetweenBucketsAsync(Arg.Any<string>(), Arg.Any<StorageBucket>(), Arg.Any<StorageBucket>(), Arg.Any<CancellationToken>()))
            .Do(c =>
            {
                string key = c.Arg<string>();
                if (key == FailCopyOf) throw new InvalidOperationException("storage went away");
                byte[] bytes = _objects[(c.ArgAt<StorageBucket>(1), key)];
                _objects[(c.ArgAt<StorageBucket>(2), key)] = key == CorruptCopyOf ? [.. bytes.Reverse()] : bytes;
                AfterCopy?.Invoke(key);
            });
    }

    public IR2Service R2 { get; }

    /// <summary>The copy of this key arrives with the right size and the wrong bytes.</summary>
    public string? CorruptCopyOf { get; set; }

    /// <summary>The copy of this key throws, as if the run died there.</summary>
    public string? FailCopyOf { get; set; }

    /// <summary>Runs after each copy: what someone else did while the move was running.</summary>
    public Action<string>? AfterCopy { get; set; }

    public int Count => _objects.Count;

    public void Put(StorageBucket bucket, string key, string content) =>
        _objects[(bucket, key)] = System.Text.Encoding.UTF8.GetBytes(content);

    public bool Has(StorageBucket bucket, string key) => _objects.ContainsKey((bucket, key));

    private byte[]? Find(NSubstitute.Core.CallInfo c) => _objects.GetValueOrDefault((c.Arg<StorageBucket>(), c.Arg<string>()));

    private List<R2ObjectInfo> List(StorageBucket bucket, string prefix) =>
        _objects.Where(o => o.Key.Bucket == bucket && o.Key.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(o => new R2ObjectInfo(o.Key.Key, DateTime.UtcNow, o.Value.Length)).ToList();
}
