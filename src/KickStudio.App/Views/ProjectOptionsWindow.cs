using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;

namespace KickStudio.App.Views;

/// <summary>Build > Project Options: entry and output, PRG/D64/CRT, the machine VICE emulates, and build profiles.</summary>
public sealed class ProjectOptionsWindow : Window
{
    private static readonly string[] FormatNames = ["PRG program", "D64 disk image (autostarts from drive 8)", "CRT cartridge"];
    private const string SameAsProject = "Same as the Output page";
    private static readonly CartridgeType[] Cartridges = Enum.GetValues<CartridgeType>();

    private readonly KickProject _project;
    private readonly Dictionary<string, BuildProfile> _profiles;
    private string _profileName;
    private bool _loadingProfile;

    private readonly TextBox _name = new();
    private readonly TextBox _entry = new();
    private readonly TextBox _outputDirectory = new();
    private readonly TextBox _outputName = new();
    private readonly TextBox _libraries = Lines("One folder per line, relative to the project");

    private readonly TextBlock _libraryWarning = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, FontSize = 12 };

    private readonly ComboBox _format = new() { ItemsSource = FormatNames, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _diskName = new() { PlaceholderText = "Project name", MaxLength = 16 };
    private readonly TextBox _diskId = new() { MaxLength = 2, Width = 60, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _diskFiles = Lines("More files for the disk, one per line, e.g. build/level1.prg");
    private readonly ComboBox _cartridge = new() { ItemsSource = Cartridges.Select(CartridgeLabel).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _cartName = new() { PlaceholderText = "Project name", MaxLength = 31 };
    private readonly StackPanel _diskPanel = new() { Spacing = 6 };
    private readonly StackPanel _cartPanel = new() { Spacing = 6 };
    private readonly TextBlock _cartHelp = Help(string.Empty);

    private readonly ComboBox _machine = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _sid = new() { ItemsSource = new[] { "The machine's own SID", "6581 (old)", "8580 (new)" }, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _reu = new() { ItemsSource = TargetSettings.ReuSizes.Select(ReuLabel).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _viceLine = Help(string.Empty);

    private readonly ComboBox _profile = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _active = new() { Content = "Use this profile for builds" };
    private readonly ComboBox _profileFormat = new() { ItemsSource = FormatNames.Prepend(SameAsProject).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _profileCartridge = new() { ItemsSource = Cartridges.Select(CartridgeLabel).Prepend(SameAsProject).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _profileCartPanel = new() { Spacing = 6 };
    private readonly TextBlock _profileCartHelp = Help(string.Empty);
    private readonly TextBox _defines = new() { PlaceholderText = "e.g. DEBUG CHEATS" };
    private readonly TextBox _kickArgs = new() { PlaceholderText = "e.g. -bytedumpfile dump.txt" };
    private readonly TextBox _viceArgs = new() { PlaceholderText = "e.g. -warp" };
    private readonly TextBox _newProfile = new() { PlaceholderText = "New profile name", Width = 180 };

    public ProjectOptionsWindow(KickProject project)
    {
        _project = project;
        var m = project.Manifest;
        _profiles = m.Profiles.ToDictionary(p => p.Key, p => p.Value.Clone());
        if (_profiles.Count == 0)
        {
            _profiles["Debug"] = new BuildProfile();
        }

        _profileName = _profiles.ContainsKey(m.ActiveProfile) ? m.ActiveProfile : _profiles.Keys.First();
        ActiveProfile = _profileName;

        Title = "Project Options";
        Width = 640;
        Height = 620;
        MinWidth = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _name.Text = m.Name;
        _entry.Text = m.Entry;
        _outputDirectory.Text = m.OutputDirectory;
        _outputName.Text = m.OutputName;
        _libraries.Text = string.Join('\n', m.LibraryDirectories);

        var t = m.Target;
        _format.SelectedIndex = (int)t.Format;
        _diskName.Text = t.DiskName;
        _diskId.Text = t.DiskId;
        _diskFiles.Text = string.Join('\n', t.DiskFiles);
        _cartridge.SelectedIndex = Array.IndexOf(Cartridges, t.Cartridge);
        _cartName.Text = t.CartridgeName;

        _machine.ItemsSource = new[] { "VICE's own setting" }.Concat(TargetSettings.Machines.Select(x => x.Name)).ToArray();
        _machine.SelectedIndex = 1 + TargetSettings.Machines.ToList().FindIndex(x => x.Id == t.Machine);
        _sid.SelectedIndex = t.Sid switch { "6581" => 1, "8580" => 2, _ => 0 };
        _reu.SelectedIndex = Math.Max(0, TargetSettings.ReuSizes.ToList().IndexOf(t.ReuSizeKb));

        var tabs = new TabControl
        {
            Items =
            {
                new TabItem { Header = "General", Content = Page(BuildGeneral()) },
                new TabItem { Header = "Output", Content = Page(BuildOutput()) },
                new TabItem { Header = "Machine", Content = Page(BuildMachine()) },
                new TabItem { Header = "Profiles", Content = Page(BuildProfiles()) },
            },
        };

        var cancel = new Button { Content = "Cancel" };
        cancel.Click += (_, _) => Close(false);
        var save = new Button { Content = "Save", IsDefault = true, Classes = { "accent" } };
        save.Click += (_, _) =>
        {
            if (Apply())
            {
                Close(true);
            }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 8, 16, 16) };
        buttons.Children.Add(Error);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(tabs);
        Content = root;

        _libraries.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                UpdateLibraryWarning();
            }
        };
        _format.SelectionChanged += (_, _) => UpdateOutput();
        _cartridge.SelectionChanged += (_, _) => UpdateOutput();
        _profileFormat.SelectionChanged += (_, _) => OnProfileOutputChanged();
        _profileCartridge.SelectionChanged += (_, _) => OnProfileOutputChanged();
        _machine.SelectionChanged += (_, _) => UpdateViceLine();
        _sid.SelectionChanged += (_, _) => UpdateViceLine();
        _reu.SelectionChanged += (_, _) => UpdateViceLine();
        _viceArgs.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                UpdateViceLine();
            }
        };
        _profile.SelectionChanged += (_, _) => SwitchProfile();
        _active.IsCheckedChanged += (_, _) =>
        {
            if (!_loadingProfile && _active.IsChecked == true)
            {
                ActiveProfile = _profileName;
            }

            _active.IsEnabled = _active.IsChecked != true;
        };

        RefreshProfiles();
        UpdateLibraryWarning();
        UpdateOutput();
        UpdateViceLine();
    }

    /// <summary>The profile builds use after saving.</summary>
    internal string ActiveProfile { get; private set; }

    internal TextBlock Error { get; } = new() { Foreground = Brushes.OrangeRed, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };

    // ----- Tests -----

    internal void SetFormat(OutputFormat format) => _format.SelectedIndex = (int)format;

    internal void SetCartridge(CartridgeType type) => _cartridge.SelectedIndex = Array.IndexOf(Cartridges, type);

    /// <summary>Picks the shown profile's output type and cartridge type (null: same as the Output page).</summary>
    internal void SetProfileOutput(OutputFormat? format, CartridgeType? cartridge = null)
    {
        _profileFormat.SelectedIndex = format is { } f ? 1 + (int)f : 0;
        _profileCartridge.SelectedIndex = cartridge is { } c ? 1 + Array.IndexOf(Cartridges, c) : 0;
    }

    internal void SelectProfileForTest(string name) => _profile.SelectedItem = name;

    internal OutputFormat? ProfileFormatForTest => ReadProfileFormat();

    internal bool ProfileCartPanelVisible => _profileCartPanel.IsVisible;

    internal void SetMachine(string id, int sidIndex, int reuKb)
    {
        _machine.SelectedIndex = 1 + TargetSettings.Machines.ToList().FindIndex(x => x.Id == id);
        _sid.SelectedIndex = sidIndex;
        _reu.SelectedIndex = TargetSettings.ReuSizes.ToList().IndexOf(reuKb);
    }

    internal void SetProfileFields(string defines, string kick, string vice)
    {
        _defines.Text = defines;
        _kickArgs.Text = kick;
        _viceArgs.Text = vice;
    }

    internal void SetDisk(string name, string id, string files)
    {
        _diskName.Text = name;
        _diskId.Text = id;
        _diskFiles.Text = files;
    }

    internal void SetOutputName(string name) => _outputName.Text = name;

    internal void SetLibraries(string folders) => _libraries.Text = folders;

    internal string? LibraryWarningForTest => _libraryWarning.IsVisible ? _libraryWarning.Text : null;

    internal void AddProfileForTest(string name)
    {
        _newProfile.Text = name;
        AddProfile();
    }

    internal string ViceLineForTest => _viceLine.Text ?? string.Empty;

    internal bool DiskPanelVisible => _diskPanel.IsVisible;

    internal bool CartPanelVisible => _cartPanel.IsVisible;

    // ----- Pages -----

    private Control BuildGeneral()
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Field("Project name", _name));
        panel.Children.Add(Field("Entry source file", _entry));
        panel.Children.Add(Help("The file Kick Assembler starts from, relative to the project folder."));
        panel.Children.Add(Field("Output folder", _outputDirectory));
        panel.Children.Add(Field("Output name (without extension)", _outputName));
        panel.Children.Add(Field("Library folders (#import searches these)", _libraries));
        panel.Children.Add(_libraryWarning);
        return panel;
    }

    private Control BuildOutput()
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Field("Build makes", _format));
        panel.Children.Add(Help("Every build writes the .prg. With D64 or CRT it is also packed into a disk or cartridge image in the output folder, and Run and Debug start that image in VICE. A profile can make something else: choose it on the Profiles page."));

        _diskPanel.Children.Add(Field("Disk name", _diskName));
        _diskPanel.Children.Add(Field("Disk ID", _diskId));
        _diskPanel.Children.Add(Field("Extra files", _diskFiles));
        _diskPanel.Children.Add(Help("The program is the first file, so LOAD\"*\",8,1 and VICE's autostart run it. Extra files are written after it under their own names, for loaders and level data."));
        panel.Children.Add(_diskPanel);

        _cartPanel.Children.Add(Field("Cartridge type", _cartridge));
        _cartPanel.Children.Add(Field("Cartridge name", _cartName));
        _cartPanel.Children.Add(_cartHelp);
        panel.Children.Add(_cartPanel);
        return panel;
    }

    private Control BuildMachine()
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Field("C64 model", _machine));
        panel.Children.Add(Help("PAL and NTSC machines have different raster timing: pick the one your game is made for. Code using KickStudio's Auto timing detects it at run time."));
        panel.Children.Add(Field("SID chip", _sid));
        panel.Children.Add(Field("RAM Expansion Unit (REU)", _reu));
        panel.Children.Add(Help("The REU's registers are at $df00. VICE emulates the 1700/1764/1750 and bigger sizes."));
        panel.Children.Add(new TextBlock { Text = "VICE is started with", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(_viceLine);
        return panel;
    }

    private Control BuildProfiles()
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Field("Profile", _profile));
        panel.Children.Add(_active);
        panel.Children.Add(Field("Build makes", _profileFormat));
        _profileCartPanel.Children.Add(Field("Cartridge type", _profileCartridge));
        _profileCartPanel.Children.Add(_profileCartHelp);
        panel.Children.Add(_profileCartPanel);
        panel.Children.Add(Help("Disk and cartridge names, the disk ID and extra files are on the Output page."));
        panel.Children.Add(Field("Defines (#if symbols, separated by spaces)", _defines));
        panel.Children.Add(Field("Extra Kick Assembler arguments", _kickArgs));
        panel.Children.Add(Field("Extra VICE arguments (after the Machine settings, so they win)", _viceArgs));
        var add = new Button { Content = "Add" };
        add.Click += (_, _) => AddProfile();
        var remove = new Button { Content = "Remove this profile" };
        remove.Click += (_, _) => RemoveProfile();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(_newProfile);
        row.Children.Add(add);
        row.Children.Add(remove);
        panel.Children.Add(row);
        panel.Children.Add(Help("A new profile starts as a copy of the one shown. Switch profiles for builds in Build > Profile."));
        return panel;
    }

    // ----- Behaviour -----

    /// <summary>Warns about library entries that aren't folders. They can still be saved: the folder may be made later.</summary>
    private void UpdateLibraryWarning()
    {
        var problems = SplitLines(_libraries.Text).Select(_project.LibraryDirectoryProblem).OfType<string>().ToList();
        _libraryWarning.Text = string.Join('\n', problems);
        _libraryWarning.IsVisible = problems.Count > 0;
    }

    private void UpdateOutput()
    {
        var format = (OutputFormat)Math.Max(0, _format.SelectedIndex);

        // A profile that makes a disk or cartridge uses the settings here too.
        _diskPanel.IsVisible = Makes(format, OutputFormat.D64);
        _cartPanel.IsVisible = Makes(format, OutputFormat.Crt);
        var cart = Cartridges[Math.Max(0, _cartridge.SelectedIndex)];
        _cartHelp.Text = CartridgeHelp(cart);

        _profileCartPanel.IsVisible = (ReadProfileFormat() ?? format) == OutputFormat.Crt;
        _profileCartHelp.Text = CartridgeHelp(ReadProfileCartridge() ?? cart);
    }

    /// <summary>True when the project, or any of its profiles, makes this output type.</summary>
    private bool Makes(OutputFormat projectFormat, OutputFormat wanted) =>
        projectFormat == wanted || _profiles.Values.Any(p => p.Format == wanted);

    private OutputFormat? ReadProfileFormat() => _profileFormat.SelectedIndex > 0 ? (OutputFormat)(_profileFormat.SelectedIndex - 1) : null;

    private CartridgeType? ReadProfileCartridge() => _profileCartridge.SelectedIndex > 0 ? Cartridges[_profileCartridge.SelectedIndex - 1] : null;

    private void OnProfileOutputChanged()
    {
        if (!_loadingProfile)
        {
            StoreProfile();
            UpdateOutput();
        }
    }

    private string CartridgeHelp(CartridgeType cart)
    {
        var bin = $"{(_outputName.Text ?? "game").Trim()}.bin";
        return cart switch
        {
            CartridgeType.Normal8K => "Start your code with * = $8000 (no BasicUpstart) and the CBM80 header: .word cold, warm then .byte $c3, $c2, $cd, $38, $30. Up to 8K.",
            CartridgeType.Normal16K => "Start your code with * = $8000 and the CBM80 header. Up to 16K ($8000-$bfff).",
            CartridgeType.Ultimax => "Start your code with * = $e000 (8K, your code supplies the reset vector at $fffc), or at $8000 for 16K where $e000-$ffff is the second half.",
            CartridgeType.EasyFlash => $"EasyFlash images come from a raw binary: write build/{bin} with .file [name=\"{bin}\", type=\"bin\", segments=\"...\"], 16K per bank (ROML then ROMH).",
            _ => $"Start at * = $8000. Bank n is the 8K at $8000 + n*$2000 of the program, so assemble each bank with .pseudopc $8000 (up to 4 banks). For more banks write build/{bin} with .file [name=\"{bin}\", type=\"bin\", segments=\"...\"], 8K per bank.",
        };
    }

    private TargetSettings ReadTarget() => new()
    {
        Format = (OutputFormat)Math.Max(0, _format.SelectedIndex),
        DiskName = (_diskName.Text ?? string.Empty).Trim(),
        DiskId = (_diskId.Text ?? string.Empty).Trim(),
        DiskFiles = SplitLines(_diskFiles.Text),
        Cartridge = Cartridges[Math.Max(0, _cartridge.SelectedIndex)],
        CartridgeName = (_cartName.Text ?? string.Empty).Trim(),
        Machine = _machine.SelectedIndex > 0 ? TargetSettings.Machines[_machine.SelectedIndex - 1].Id : string.Empty,
        Sid = _sid.SelectedIndex switch { 1 => "6581", 2 => "8580", _ => string.Empty },
        ReuSizeKb = TargetSettings.ReuSizes[Math.Max(0, _reu.SelectedIndex)],
    };

    private void UpdateViceLine()
    {
        var args = ReadTarget().ViceArguments().Concat(CommandLine.Split(_viceArgs.Text)).ToList();
        _viceLine.Text = args.Count == 0 ? "(no extra arguments)" : CommandLine.Join(args);
    }

    private void RefreshProfiles()
    {
        _loadingProfile = true;
        _profile.ItemsSource = _profiles.Keys.ToList();
        _profile.SelectedItem = _profileName;
        _loadingProfile = false;
        ShowProfile();
    }

    private void ShowProfile()
    {
        _loadingProfile = true;
        var p = _profiles[_profileName];
        _defines.Text = string.Join(' ', p.Defines);
        _kickArgs.Text = CommandLine.Join(p.KickArguments);
        _viceArgs.Text = CommandLine.Join(p.ViceArguments);
        SetProfileOutput(p.Format, p.Cartridge);
        _active.IsChecked = _profileName == ActiveProfile;
        _active.IsEnabled = _profileName != ActiveProfile;
        _loadingProfile = false;
        UpdateOutput();
        UpdateViceLine();
    }

    private void StoreProfile()
    {
        if (_profiles.TryGetValue(_profileName, out var p))
        {
            p.Defines = CommandLine.Split((_defines.Text ?? string.Empty).Replace(',', ' '));
            p.KickArguments = CommandLine.Split(_kickArgs.Text);
            p.ViceArguments = CommandLine.Split(_viceArgs.Text);
            p.Format = ReadProfileFormat();
            p.Cartridge = ReadProfileCartridge();
        }
    }

    private void SwitchProfile()
    {
        if (_loadingProfile || _profile.SelectedItem is not string name || name == _profileName)
        {
            return;
        }

        StoreProfile();
        _profileName = name;
        ShowProfile();
    }

    private void AddProfile()
    {
        var name = (_newProfile.Text ?? string.Empty).Trim();
        if (name.Length == 0 || _profiles.ContainsKey(name))
        {
            Error.Text = name.Length == 0 ? "Type a name for the new profile." : $"There is already a profile called {name}.";
            return;
        }

        StoreProfile();
        _profiles[name] = _profiles[_profileName].Clone();
        _profileName = name;
        _newProfile.Text = string.Empty;
        Error.Text = string.Empty;
        RefreshProfiles();
    }

    private void RemoveProfile()
    {
        if (_profiles.Count <= 1)
        {
            Error.Text = "A project needs at least one profile.";
            return;
        }

        _profiles.Remove(_profileName);
        if (ActiveProfile == _profileName)
        {
            ActiveProfile = _profiles.Keys.First();
        }

        _profileName = ActiveProfile;
        RefreshProfiles();
    }

    /// <summary>Checks the fields and writes them to the project file. Returns false (with a message) when something is wrong.</summary>
    internal bool Apply()
    {
        StoreProfile();
        var entry = (_entry.Text ?? string.Empty).Trim();
        var outputName = (_outputName.Text ?? string.Empty).Trim();
        var outputDirectory = (_outputDirectory.Text ?? string.Empty).Trim();
        var target = ReadTarget();
        string? problem = null;
        if (entry.Length == 0)
        {
            problem = "Enter the entry source file.";
        }
        else if (!File.Exists(_project.Resolve(entry)))
        {
            problem = $"The entry file {entry} does not exist.";
        }
        else if (outputName.Length == 0 || outputName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            problem = "Enter an output name without slashes or special characters.";
        }
        else if (outputDirectory.Length == 0)
        {
            problem = "Enter an output folder.";
        }
        else if (Makes(target.Format, OutputFormat.D64) && target.DiskId.Length != 2)
        {
            problem = "The disk ID needs two characters.";
        }

        if (problem is not null)
        {
            Error.Text = problem;
            return false;
        }

        var m = _project.Manifest;
        m.Name = string.IsNullOrWhiteSpace(_name.Text) ? m.Name : _name.Text.Trim();
        m.Entry = entry;
        m.OutputDirectory = outputDirectory;
        m.OutputName = outputName;
        m.LibraryDirectories = SplitLines(_libraries.Text);
        target.Normalize();
        m.Target = target;
        m.Profiles = _profiles;
        m.ActiveProfile = ActiveProfile;
        _project.Save();
        Error.Text = string.Empty;
        return true;
    }

    // ----- Helpers -----

    private static string CartridgeLabel(CartridgeType type) => type switch
    {
        CartridgeType.Normal8K => "Normal 8K ($8000)",
        CartridgeType.Normal16K => "Normal 16K ($8000-$bfff)",
        CartridgeType.Ultimax => "Ultimax ($e000)",
        CartridgeType.Ocean => "Ocean (8K banks, up to 512K)",
        CartridgeType.MagicDesk => "Magic Desk (8K banks, up to 1M)",
        CartridgeType.EasyFlash => "EasyFlash (16K banks, up to 1M)",
        _ => CartridgeImage.Describe(type),
    };

    private static string ReuLabel(int kb) => kb switch
    {
        0 => "None",
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{kb}K"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{kb / 1024}M"),
    };

    private static List<string> SplitLines(string? text) =>
        (text ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private static TextBox Lines(string placeholder) => new() { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 70, PlaceholderText = placeholder };

    private static TextBlock Help(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12 };

    private static Control Field(string label, Control control)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(control);
        return panel;
    }

    private static Control Page(Control content) => new ScrollViewer { Content = new Border { Padding = new Thickness(16, 8), Child = content } };
}
