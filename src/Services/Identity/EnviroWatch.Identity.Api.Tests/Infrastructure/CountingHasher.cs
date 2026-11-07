using EnviroWatch.Identity.Api.Domain.Security;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>Bọc hasher THẬT và đếm số lần kiểm — để chứng minh tất định rằng mọi nhánh đăng nhập tốn đúng một phép băm.</summary>
public sealed class CountingHasher : IPasswordHasher
{
    private readonly IPasswordHasher _inner;
    private int _verifies;

    public CountingHasher(IPasswordHasher inner)
    {
        _inner = inner;
    }

    public int Verifies => Volatile.Read(ref _verifies);

    public int VerifiesWithoutHash { get; private set; }

    public string Hash(string password) => _inner.Hash(password);

    public bool Verify(string password, string? hash)
    {
        Interlocked.Increment(ref _verifies);
        if (hash is null)
        {
            VerifiesWithoutHash++;
        }

        return _inner.Verify(password, hash);
    }

    public bool NeedsRehash(string hash) => _inner.NeedsRehash(hash);

    public void Reset()
    {
        _verifies = 0;
        VerifiesWithoutHash = 0;
    }
}
