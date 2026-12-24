using SekoBot.Capture;
using SekoBot.Memory;

namespace SekoBot.Bot;

/// <summary>The screens kept to see what went wrong (deaths, windows not closing…); the old ones go by <see cref="OldPictures"/>.</summary>
internal sealed partial class BotEngine
{
    private int _framesKept;
    /// <summary>Screens kept a run of PARDUS, at most.</summary>
    private const int KeepFramesMost = 20;

    /// <summary>Where the screens are kept.</summary>
    internal static string WrongFolder => Path.Combine(Config.ProfileStore.Directory, "ekran-uyumsuz");

    /// <summary>Memory said dead / the button ready last time (to keep each screen once).</summary>
    private bool _screenDead, _screenReviveReady;
    private int _deathFramesKept;

    /// <summary>
    /// The death window as the game shows it, kept to learn it from (it can't be brought on at will): once when
    /// the character dies ("Burada yeniden başla" still grey), once when the button can be clicked.
    /// </summary>
    private void KeepDeathScreens(Frame frame, WorldSnapshot world)
    {
        // The picture comes with the next frame (see PlainFarm).
        if (!frame.HasPixels)
            return;
        if (world.Dead && !_screenDead || world.ReviveReady && !_screenReviveReady)
        {
            string what = world.ReviveReady ? "olum-dugme-hazir" : "olum-pencere";
            if (_deathFramesKept < 6)
            {
                _framesKept--; // not counted with the wrong readings
                if (KeepFrame(frame, what) is { } kept)
                {
                    _deathFramesKept++;
                    _log($"👁 Ölüm ekranı kaydedildi (görüntüden tanımayı öğrenmek için): {kept}");
                }
                else
                    _framesKept++;
            }
        }
        (_screenDead, _screenReviveReady) = (world.Dead, world.ReviveReady);
    }

    /// <summary>The screen kept in <see cref="WrongFolder"/>, named by what memory said; null: not kept.</summary>
    private string? KeepFrame(Frame frame, string what)
    {
        if (_framesKept >= KeepFramesMost)
            return null;
        try
        {
            Directory.CreateDirectory(WrongFolder);
            string name = $"{DateTime.Now:yyyyMMdd-HHmmss}_{what}.png";
            Recording.RecordingFormat.SavePng(frame, Path.Combine(WrongFolder, name));
            _framesKept++;
            return name;
        }
        catch (Exception ex)
        {
            _log("Ekran kaydedilemedi: " + ex.Message);
            return null;
        }
    }
}
