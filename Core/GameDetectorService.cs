using System.Diagnostics;
using System.IO;
using System.Windows.Threading;

namespace AetherV2.Core;

/// <summary>
/// Lightweight background game process detector (Auto Game Mode).
/// Polls process names on a background thread every 6 seconds with minimal CPU/RAM overhead
/// and notifies the browser when a known PC game starts or exits.
/// </summary>
public sealed class GameDetectorService : IDisposable
{
    private static readonly Dictionary<string, string> KnownGames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aces"] = "War Thunder",
        ["cs2"] = "Counter-Strike 2",
        ["VALORANT-Win64-Shipping"] = "VALORANT",
        ["League of Legends"] = "League of Legends",
        ["dota2"] = "Dota 2",
        ["eldenring"] = "Elden Ring",
        ["Cyberpunk2077"] = "Cyberpunk 2077",
        ["GTA5"] = "GTA V",
        ["GTA5_Enhanced"] = "GTA V Enhanced",
        ["RDR2"] = "Red Dead Redemption 2",
        ["FortniteClient-Win64-Shipping"] = "Fortnite",
        ["r5apex"] = "Apex Legends",
        ["Overwatch"] = "Overwatch 2",
        ["bg3"] = "Baldur's Gate 3",
        ["bg3_dx11"] = "Baldur's Gate 3",
        ["helldivers2"] = "Helldivers 2",
        ["RainbowSix"] = "Rainbow Six Siege",
        ["RainbowSix_Vulkan"] = "Rainbow Six Siege",
        ["EscapeFromTarkov"] = "Escape from Tarkov",
        ["RustClient"] = "Rust",
        ["WorldOfTanks"] = "World of Tanks",
        ["WorldOfWarships"] = "World of Warships",
        ["RocketLeague"] = "Rocket League",
        ["witcher3"] = "The Witcher 3",
        ["cod"] = "Call of Duty",
        ["BF2042"] = "Battlefield 2042",
        ["StarCitizen"] = "Star Citizen",
        ["Minecraft.Windows"] = "Minecraft",
        ["PUBG"] = "PUBG",
        ["TslGame"] = "PUBG",
        ["DeadByDaylight-Win64-Shipping"] = "Dead by Daylight",
        ["Destiny2"] = "Destiny 2",
        ["Warframe.x64"] = "Warframe",
        ["PathOfExileSteam"] = "Path of Exile",
        ["PathOfExile_x64Steam"] = "Path of Exile",
        ["PathOfExile2Steam"] = "Path of Exile 2",
        ["Marvel-Win64-Shipping"] = "Marvel Rivals",
        ["SoTGame"] = "Sea of Thieves",
        ["ReadyOrNot-Win64-Shipping"] = "Ready or Not",
        ["SquadGame"] = "Squad",
        ["arma3_x64"] = "Arma 3",
        ["DCS"] = "DCS World",
        ["eurotrucks2"] = "Euro Truck Simulator 2",
        ["ForzaHorizon5"] = "Forza Horizon 5",
        ["FC25"] = "EA Sports FC 25",
        ["FC24"] = "EA Sports FC 24",
    };

    private readonly DispatcherTimer _timer;
    private bool _checking;
    public string? ActiveGameName { get; private set; }
    public event Action<string?>? GameStateChanged;

    public GameDetectorService()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    private async Task PollAsync()
    {
        if (_checking) return;
        if (!App.Settings.Data.AutoGameModeEnabled)
        {
            if (ActiveGameName != null)
            {
                ActiveGameName = null;
                GameStateChanged?.Invoke(null);
            }
            return;
        }

        _checking = true;
        try
        {
            var customList = App.Settings.Data.CustomGameProcesses ?? [];
            string? detected = await Task.Run(() => DetectRunningGame(customList));
            if (!string.Equals(detected, ActiveGameName, StringComparison.OrdinalIgnoreCase))
            {
                ActiveGameName = detected;
                GameStateChanged?.Invoke(detected);
            }
        }
        catch { }
        finally { _checking = false; }
    }

    private static string? DetectRunningGame(List<string> customProcesses)
    {
        Process[]? procs = null;
        try
        {
            procs = Process.GetProcesses();
            foreach (var p in procs)
            {
                try
                {
                    var name = p.ProcessName;
                    if (KnownGames.TryGetValue(name, out var display))
                        return display;
                    if (customProcesses.Count > 0)
                    {
                        foreach (var c in customProcesses)
                        {
                            var clean = Path.GetFileNameWithoutExtension((c ?? "").Trim());
                            if (!string.IsNullOrEmpty(clean) && name.Equals(clean, StringComparison.OrdinalIgnoreCase))
                                return clean;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (procs != null)
                foreach (var p in procs) try { p.Dispose(); } catch { }
        }
        return null;
    }

    public void Dispose() => _timer.Stop();
}
