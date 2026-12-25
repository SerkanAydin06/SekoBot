using System.Text.Json;

namespace SekoBot.Config;

/// <summary>One of the user's accounts in the game, on this computer only.</summary>
internal sealed class Account
{
    public string Name { get; set; } = "";
    /// <summary>Kept by Windows' own protection (<see cref="Secret"/>): a copied file holds nothing usable. "": the one the
    /// game keeps in its box is left there (the user: the same for all of them).</summary>
    public string Password { get; set; } = "";
    /// <summary>The character last played with it ("" until it was in the game once: then the one the game shows).</summary>
    public string Character { get; set; } = "";
    /// <summary>When the game said the account is closed.</summary>
    public DateTime? Closed { get; set; }
}

/// <summary>
/// The accounts the user typed in and the one to log in with (the user, 2026-12-25: characters raised for friends, each on
/// an account of its own). In the data folder, not in the shared pool, not readable from afar, the passwords encrypted.
/// </summary>
internal sealed class AccountBook
{
    public const string FileName = "hesaplar.json";

    public List<Account> Accounts { get; set; } = [];
    /// <summary>The one to log in with; "": the details the game keeps itself.</summary>
    public string Chosen { get; set; } = "";
    /// <summary>The one PARDUS typed in at the last login.</summary>
    public string SignedIn { get; set; } = "";

    private string? _file;

    public Account? Current => Find(Chosen);

    public Account? Find(string name) => name.Length == 0 ? null : Accounts.FirstOrDefault(a => a.Name.Equals(name, StringComparison.Ordinal));

    public static AccountBook Load(string? file = null)
    {
        file ??= Path.Combine(ProfileStore.Directory, FileName);
        AccountBook? book = null;
        try { book = File.Exists(file) ? JsonSerializer.Deserialize<AccountBook>(File.ReadAllText(file)) : null; }
        catch (JsonException) { File.Move(file, file + ".bozuk", true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        book ??= new();
        book._file = file;
        return book;
    }

    public void Save()
    {
        if (_file == null)
            return;
        string part = _file + ".yeni";
        File.WriteAllText(part, JsonSerializer.Serialize(this));
        File.Move(part, _file, true);
    }

    /// <summary>Added, or its password changed (empty: the one in the game's own box). What is wrong; null when done.</summary>
    public string? Put(string name, string password)
    {
        name = name.Trim();
        if (name.Length == 0)
            return "Hesap adını yaz.";
        var known = Find(name);
        string kept = Secret.Protect(password);
        if (password.Length > 0 && kept.Length == 0)
            return "Windows şifreyi koruyamadı; hesap kaydedilmedi.";
        if (known == null)
            Accounts.Add(known = new Account { Name = name });
        known.Password = kept;
        Save();
        return null;
    }

    public void Remove(string name)
    {
        Accounts.RemoveAll(a => a.Name.Equals(name, StringComparison.Ordinal));
        if (Chosen == name)
            Chosen = "";
        if (SignedIn == name)
            SignedIn = "";
        Save();
    }

    /// <summary>
    /// The character to go in with on the character select. An account from the list: the one meant when it has it, else the
    /// one the game shows (2026-12-25: a new account was waited on for the character of the one before).
    /// </summary>
    public string CharacterFor(string meant, string shown, IReadOnlyList<string> has)
    {
        bool ours = SignedIn.Length > 0 && SignedIn == Chosen;
        return shown.Length > 0 && (meant.Length == 0 || ours && has.Count > 0 && !has.Contains(meant)) ? shown : meant;
    }

    /// <summary>In the game with this character: noted for the account PARDUS logged in with.</summary>
    public void Entered(string character)
    {
        if (Find(SignedIn) is not { } account || account.Character == character && account.Closed == null)
            return;
        (account.Character, account.Closed) = (character, null);
        Save();
    }
}
