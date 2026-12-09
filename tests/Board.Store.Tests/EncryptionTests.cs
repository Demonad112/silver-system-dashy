using System.Text;
using Board.Core.Security;

namespace Board.Store.Tests;

public class EncryptionTests
{
    [Fact]
    public async Task DbFile_IsNotPlainSqlite()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Events.UpsertAsync([Samples.Make("e1")], CancellationToken.None);

        var header = new byte[16];
        await using (var fs = new FileStream(t.DbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await fs.ReadExactlyAsync(header);
        }

        Assert.NotEqual("SQLite format 3\0", Encoding.ASCII.GetString(header));
    }

    [Fact]
    public async Task Subject_NeverAppearsAsPlaintextInDbFile()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        await store.Events.UpsertAsync([Samples.Make("e1", subject: "ZZ-UNIQUE-SUBJECT-MARKER")], CancellationToken.None);

        foreach (var file in Directory.EnumerateFiles(t.Dir))
        {
            await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var ms = new MemoryStream();
            await fs.CopyToAsync(ms);
            Assert.DoesNotContain("ZZ-UNIQUE-SUBJECT-MARKER", Encoding.Latin1.GetString(ms.ToArray()), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task WrongKey_FailsClosed()
    {
        using var t = new TempStore();
        await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);

        await Assert.ThrowsAsync<StoreAccessException>(() => BoardStore.OpenAsync(t.DbPath, TempStore.Key(2), CancellationToken.None));
    }

    [Fact]
    public async Task SubjectColumn_IsCiphertextEvenWithCorrectKey()
    {
        using var t = new TempStore();
        var store = await BoardStore.OpenAsync(t.DbPath, TempStore.Key(1), CancellationToken.None);
        var e = Samples.Make("e1", subject: "plain subject");
        await store.Events.UpsertAsync([e], CancellationToken.None);

        await using var conn = await store.Factory.OpenAsync(CancellationToken.None);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT subject_ct FROM events WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", e.Id);
        var blob = (byte[])(await cmd.ExecuteScalarAsync())!;

        Assert.DoesNotContain("plain subject", Encoding.UTF8.GetString(blob), StringComparison.Ordinal);
        Assert.Equal(12 + 16 + Encoding.UTF8.GetByteCount("plain subject"), blob.Length);
    }

    [Fact]
    public void SubjectProtector_RejectsTamperAndRowSwap()
    {
        var protector = new SubjectProtector(new byte[IKeyProvider.KeyLength]);
        var blob = protector.Protect("id-1", "hello");

        Assert.Equal("hello", protector.Unprotect("id-1", blob));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect("id-2", blob));
        blob[^1] ^= 0x01;
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect("id-1", blob));
    }

    [Fact]
    public void StaticKeyProvider_RejectsWrongLength()
    {
        Assert.Throws<ArgumentException>(() => new StaticKeyProvider(new byte[5]));
    }
}
