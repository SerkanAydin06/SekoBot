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
    /// <summary>What it does in its turn (the user, 2027-01-02: "biri pazar biri farm biri balık yapacak"): <see cref="Farm"/>,
    /// <see cref="Market"/> or <see cref="Fishing"/>, the numbers of the pages at the top.</summary>
    public int Work { get; set; }
    public const int Farm = 0, Market = 1, Fishing = 2;

    /// <summary>Hours of work in one turn when the accounts are played in turn; 0: left out.</summary>
    public double Hours { get; set; } = 3;
    /// <summary>Worked in the turn going on.</summary>
    public double PlayedMinutes { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool TurnDone => Hours > 0 && PlayedMinutes >= Hours * 60;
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

    /// <summary>Played one after the other, each its <see cref="Account.Hours"/>, in the list's order, over and over.</summary>
    public bool Rotate { get; set; }

    private string? _file;
    /// <summary>The file was there but couldn't be read: what is in it isn't known, so it isn't written over.</summary>
    private bool _unread;

    public Account? Current => Find(Chosen);

    public Account? Find(string name) => name.Length == 0 ? null : Accounts.FirstOrDefault(a => a.Name.Equals(name, StringComparison.Ordinal));

    public static AccountBook Load(string? file = null)
    {
        file ??= Path.Combine(ProfileStore.Directory, FileName);
        AccountBook? book = null;
        bool unread = false;
        try { book = File.Exists(file) ? JsonSerializer.Deserialize<AccountBook>(Trouble.ReadPatiently(file)) : null; }
        catch (JsonException) { File.Move(file, file + ".bozuk", true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            unread = true;
            Trouble.Tell("Hesap listesi şu an okunamıyor; üzerine yazılmayacak", ex);
        }
        book ??= new();
        (book._file, book._unread) = (file, unread);
        return book;
    }

    public void Save()
    {
        if (_file == null)
            return;
        if (_unread)
        {
            var kept = Load(_file);
            if (kept._unread)
                throw new IOException("Hesap listesi okunamıyor; eskisi silinmesin diye yazılmadı.");
            Accounts.AddRange(kept.Accounts.Where(a => Find(a.Name) == null).ToList());
            if (Chosen.Length == 0)
                Chosen = kept.Chosen;
            _unread = false;
        }
        Trouble.WriteSafely(_file, JsonSerializer.Serialize(this));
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

    /// <summary>Turns can be taken: at least two accounts with hours that can be played.</summary>
    public bool CanRotate => Accounts.Count(a => a.Hours > 0 && a.Closed == null) >= 2;

    /// <summary>"Sırayla oyna" on or off (and saved); on: the one playing now, else the first, is the one to go on with.</summary>
    public void SetRotate(bool on, string character)
    {
        Rotate = on;
        if (on && Current == null)
            Chosen = (Playing(character) ?? Accounts.First(a => a.Hours > 0 && a.Closed == null)).Name;
        Save();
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

    /// <summary>The account being played: the character's, else the one logged in with, else the chosen one — unless that one
    /// is known to play another character (logged in by hand: its time isn't this one's).</summary>
    public Account? Playing(string character) =>
        (character.Length > 0 ? Accounts.Find(a => a.Character.Equals(character, StringComparison.Ordinal)) : null) ?? Find(SignedIn)
        ?? (character.Length > 0 && Current is { Character.Length: > 0 } ? null : Current);

    /// <summary>Whose turn comes after the account <paramref name="name"/>; null: no other one can be played.</summary>
    public Account? After(string name, IReadOnlySet<string>? without = null)
    {
        int at = Accounts.FindIndex(a => a.Name.Equals(name, StringComparison.Ordinal));
        for (int i = 1; i <= Accounts.Count; i++)
            if (Accounts[(at + i) % Accounts.Count] is { Hours: > 0, Closed: null } next && next.Name != name && without?.Contains(next.Name) != true)
                return next;
        return null;
    }

    /// <summary>The account's turn begins: chosen to log in with. Only turns that were played out are counted from 0 again; one
    /// cut short (stopped, an update, a login that failed) goes on with the time it has left.</summary>
    public void BeginTurn(Account next)
    {
        foreach (var a in Accounts.Where(a => a.TurnDone))
            a.PlayedMinutes = 0;
        Chosen = next.Name;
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
