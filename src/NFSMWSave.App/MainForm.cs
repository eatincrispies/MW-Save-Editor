using System.Diagnostics;
using NFSMWSave.Core;

namespace NFSMWSave.App;

public sealed class MainForm : Form
{
    private const string AppName = "NFSMW Save Editor";
    private const string SaveFilter = "All Most Wanted saves|*.*|GameCube save (*.gci)|*.gci|PS2 save (*.psu;*.max;*.cbs;*.psv)|*.psu;*.max;*.cbs;*.psv";
    private readonly DarkTabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly List<EditorPage> _pages = [new CareerPage(), new BlacklistPage(), new CarsPage(), new RacesPage(), new MarkersPage(), new RapSheetPage(), new OptionsPage()];
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _integrity = new();
    private readonly FlowLayoutPanel _summary = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, BackColor = Theme.Back, Padding = new Padding(Ui.S(6), Ui.S(3), 0, Ui.S(4)) };
    private readonly Label _sumProfile = SummaryValue();
    private readonly Label _sumPlatform = SummaryValue();
    private readonly Label _sumRank = SummaryValue();
    private readonly Label _sumCash = SummaryValue();
    private readonly Label _sumBounty = SummaryValue();
    private readonly Label _sumCar = SummaryValue();
    private readonly ToolStripMenuItem _profiles = new("Open from &game folder");
    private readonly ToolStripMenuItem _save = new("&Save", null, null, Keys.Control | Keys.S);
    private readonly ToolStripMenuItem _saveAs = new("Save &As...", null, null, Keys.Control | Keys.Shift | Keys.S);
    private readonly ToolStripMenuItem _import = new("&Import");
    private readonly ToolStripMenuItem _export = new("&Export");
    private readonly ToolStripMenuItem _verify = new("&Verify Save");
    private readonly ToolStripMenuItem _match = new("&Match My Game's Car List...");
    private readonly ToolStripMenuItem _gameFolder = new("Set &Game Folder...");
    private readonly ToolStripMenuItem _update = new("&Update Save From Game Files...");
    private GameInstall? _game;
    private readonly HashSet<string> _backedUp = new(StringComparer.OrdinalIgnoreCase);
    private readonly TableLayoutPanel _welcome = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1, BackColor = Theme.Back };
    private SaveFile? _file;
    private bool _dirty;
    private bool _warmed;
    private const int WarmBatch = 15;

    public MainForm(string? path = null)
    {
        Text = AppName;
        BackColor = Theme.Back;
        Load += (_, _) => Theme.Apply(this);
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(Ui.S(960), Ui.S(640));
        MinimumSize = Size;
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
        {
            if (iconStream is not null)
            {
                Icon = new Icon(iconStream);
            }
        }

        var images = new ImageList { ImageSize = new Size(Ui.S(20), Ui.S(20)), ColorDepth = ColorDepth.Depth32Bit };
        foreach (var page in _pages)
        {
            images.Images.Add(page.IconName, Centered(Assets.Icon(page.IconName), images.ImageSize));
            var tab = new TabPage(page.Title) { ImageKey = page.IconName, BackColor = Theme.Back, UseVisualStyleBackColor = false };
            tab.Controls.Add(page);
            _tabs.TabPages.Add(tab);
            page.Edited += MarkDirty;
            page.BulkEdited += () =>
            {
                MarkDirty();
                ReloadPages();
            };
        }
        _tabs.ImageList = images;
        _tabs.Enabled = false;
        _tabs.Visible = false;
        _summary.Visible = false;

        var statusStrip = new StatusStrip { SizingGrip = true };
        statusStrip.Items.AddRange([_status, _integrity]);

        _summary.Controls.AddRange([
            SummaryCell("Profile", _sumProfile, 95),
            SummaryCell("Platform", _sumPlatform, 120),
            SummaryCell("Blacklist", _sumRank, 110),
            SummaryCell("Cash", _sumCash, 125),
            SummaryCell("Bounty", _sumBounty, 125),
            SummaryCell("Current car", _sumCar, 260),
        ]);

        var menu = BuildMenu();
        Controls.Add(BuildWelcome());
        Controls.Add(_tabs);
        Controls.Add(_summary);
        Controls.Add(menu);
        Controls.Add(statusStrip);
        MainMenuStrip = menu;

        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && ConfirmDiscard())
            {
                OpenFile(files[0]);
            }
        };
        FormClosing += (_, e) => e.Cancel = !ConfirmDiscard();
        LoadGame(AppSettings.GameFolder ?? AppSettings.FindInstalledGame());
        UpdateChrome();
        _status.Text = "Open a Most Wanted save to begin.";
        if (path is not null)
        {
            Shown += (_, _) => OpenFile(path);
        }
    }

    public TabControl Tabs => _tabs;

    private Control BuildWelcome()
    {
        var title = new Label { Text = "No save open", AutoSize = true, Font = new Font("Segoe UI Semibold", 14f), Anchor = AnchorStyles.None, Margin = new Padding(Ui.S(4)) };
        var hint = new Label { Text = "Open a save to start editing. You can also drag a save file onto this window.", AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.None, Margin = new Padding(Ui.S(4), Ui.S(2), Ui.S(4), Ui.S(10)) };
        var open = Ui.Action("Open Save...", BrowseOpen, 130);
        open.Anchor = AnchorStyles.None;
        var column = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Theme.Back, Anchor = AnchorStyles.None };
        column.Controls.Add(title);
        column.Controls.Add(hint);
        column.Controls.Add(open);
        _welcome.Controls.Add(column, 0, 0);
        return _welcome;
    }

    private static Label SummaryValue() => new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 10f), Margin = new Padding(0) };

    private static Control SummaryCell(string caption, Label value, int width)
    {
        var title = new Label { Text = caption, AutoSize = true, Font = new Font("Segoe UI", 8f), ForeColor = Theme.Muted, Margin = new Padding(0) };
        var cell = Ui.Column(title, value);
        cell.MinimumSize = new Size(Ui.S(width), 0);
        cell.Margin = new Padding(Ui.S(4), 0, Ui.S(4), 0);
        return cell;
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        var open = new ToolStripMenuItem("&Open...", null, (_, _) => BrowseOpen(), Keys.Control | Keys.O);
        _save.Click += (_, _) => SaveCurrent();
        _saveAs.Click += (_, _) => SaveCurrentAs();
        var exit = new ToolStripMenuItem("E&xit", null, (_, _) => Close());
        _profiles.DropDownOpening += (_, _) => FillProfiles();
        _profiles.DropDownItems.Add(new ToolStripMenuItem("(none)") { Enabled = false });
        _export.DropDownItems.Add(new ToolStripMenuItem("&JSON...", null, (_, _) => ExportSave(ExportFormat.Json)));
        _export.DropDownItems.Add(new ToolStripMenuItem("&XML...", null, (_, _) => ExportSave(ExportFormat.Xml)));
        _import.DropDownItems.Add(new ToolStripMenuItem("&JSON...", null, (_, _) => ImportSave(ExportFormat.Json)));
        _import.DropDownItems.Add(new ToolStripMenuItem("&XML...", null, (_, _) => ImportSave(ExportFormat.Xml)));
        file.DropDownItems.AddRange([open, _profiles, new ToolStripSeparator(), _save, _saveAs, new ToolStripSeparator(), _import, _export, new ToolStripSeparator(), exit]);

        var tools = new ToolStripMenuItem("&Tools");
        _verify.Click += (_, _) => ShowVerify();
        _match.Click += (_, _) => MatchCarList();
        _gameFolder.Click += (_, _) => ChooseGameFolder();
        _update.Click += (_, _) => UpdateFromGame();
        tools.DropDownItems.AddRange([_verify, _match, new ToolStripSeparator(), _gameFolder, _update]);

        var help = new ToolStripMenuItem("&Help");
        var howTo = new ToolStripMenuItem("&How to Use");
        foreach (var guide in HowToDialog.Guides)
        {
            howTo.DropDownItems.Add(new ToolStripMenuItem(guide.Platform, null, (_, _) => OpenWindow(new HowToDialog(guide))));
        }
        help.DropDownItems.AddRange([howTo, new ToolStripSeparator(), new ToolStripMenuItem("&About", null, (_, _) => OpenWindow(new AboutDialog(AppName)))]);
        menu.Items.AddRange([file, tools, help]);
        return menu;
    }

    private void OpenWindow(Form window)
    {
        using (window)
        {
            window.ShowDialog(this);
        }
    }

    private static Bitmap Centered(Image? image, Size size)
    {
        var bitmap = new Bitmap(size.Width, size.Height);
        if (image is null)
        {
            return bitmap;
        }
        using var graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        var scale = Math.Min((float)size.Width / image.Width, (float)size.Height / image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        graphics.DrawImage(image, (size.Width - width) / 2, (size.Height - height) / 2, width, height);
        return bitmap;
    }

    private void FillProfiles()
    {
        _profiles.DropDownItems.Clear();
        var profiles = GameFolder.FindProfiles();
        foreach (var profile in profiles)
        {
            _profiles.DropDownItems.Add(new ToolStripMenuItem(profile.Name, null, (_, _) =>
            {
                if (ConfirmDiscard())
                {
                    OpenFile(profile.Path);
                }
            }));
        }
        if (profiles.Count == 0)
        {
            _profiles.DropDownItems.Add(new ToolStripMenuItem("(none found)") { Enabled = false });
        }
    }

    private void BrowseOpen()
    {
        if (!ConfirmDiscard())
        {
            return;
        }
        using var dialog = new OpenFileDialog { Title = "Open Most Wanted save", Filter = SaveFilter, InitialDirectory = Directory.Exists(GameFolder.Root) ? GameFolder.Root : "" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            OpenFile(dialog.FileName);
        }
    }

    public bool OpenFile(string path)
    {
        try
        {
            var file = SaveFile.Open(path);
            file.UseGame(_game);
            _file = file;
            _dirty = false;
            foreach (var page in _pages)
            {
                page.Attach(file);
            }
            _tabs.Enabled = true;
            UpdateChrome();
            WarmUp();
            var report = file.Verify();
            _status.Text = report.AllValid ? $"Opened {path}" : "This save has failed checks. Saving will repair them.";
            WarnIfForeign();
            if (file.OpenNotice is { } notice)
            {
                _status.Text = notice;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SaveFormatException)
        {
            MessageBox.Show(this, ex.Message, "Could not open file", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void WarmUp()
    {
        if (_warmed)
        {
            return;
        }
        _warmed = true;
        var queue = new Queue<Control>(_tabs.TabPages.Cast<TabPage>().SelectMany(page => page.Controls.Cast<Control>()));
        var timer = new System.Windows.Forms.Timer { Interval = 1 };
        timer.Tick += (_, _) =>
        {
            for (var i = 0; i < WarmBatch && queue.Count > 0 && !IsDisposed; i++)
            {
                var control = queue.Dequeue();
                _ = control.Handle;
                foreach (Control child in control.Controls)
                {
                    queue.Enqueue(child);
                }
            }
            if (queue.Count == 0 || IsDisposed)
            {
                timer.Stop();
                timer.Dispose();
            }
        };
        timer.Start();
    }

    private void WarnIfForeign()
    {
        if (_file is null)
        {
            return;
        }
        if (_file.Map.Platform != SavePlatform.PC)
        {
            return;
        }
        var installed = GameFolder.InstalledStamp(_file.Path);
        if (installed is not null && installed != _file.Career.StableStamp)
        {
            _status.Text = "This save was made with a different car list. Use Tools > Match My Game's Car List so your game accepts it.";
        }
    }

    private void MatchCarList()
    {
        if (_file is null)
        {
            return;
        }
        Ui.Commit(this);
        var installed = GameFolder.InstalledStamp(_file.Path);
        if (installed is null)
        {
            MessageBox.Show(this, "No other profiles were found in your game's save folder, so your game's car list stamp is unknown.", "Match car list", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (installed == _file.Career.StableStamp)
        {
            MessageBox.Show(this, "This save already matches your game.", "Match car list", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var answer = MessageBox.Show(this, $"Change this save's car list stamp from {_file.Career.StableStamp:X8} to {installed:X8}?\n\nYour game refuses a save whose stamp differs. Matching it lets the save load, but if your game has car mods the save's garage may not line up with them.", "Match car list", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer == DialogResult.Yes)
        {
            _file.Career.StableStamp = installed.Value;
            MarkDirty();
            _status.Text = "Car list stamp updated. Save to apply it.";
        }
    }

    private string? LoadGame(string? folder)
    {
        if (string.IsNullOrEmpty(folder) || !GameInstall.IsGameFolder(folder))
        {
            return "That folder doesn't have the game's GLOBAL\\attributes.bin and GLOBAL\\gameplay.bin files. Pick the folder that has speed.exe in it.";
        }
        try
        {
            _game = GameInstall.Load(folder);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return $"The game files in that folder couldn't be read.\n\n{ex.Message}";
        }
    }

    private void ChooseGameFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Pick your Most Wanted install folder (the one with speed.exe in it).", UseDescriptionForTitle = true, InitialDirectory = _game?.Folder ?? "" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        var problem = LoadGame(dialog.SelectedPath);
        if (problem is not null)
        {
            MessageBox.Show(this, problem, "Game folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        AppSettings.GameFolder = _game!.Folder;
        if (_file is not null)
        {
            Ui.Commit(this);
            _file.UseGame(_game);
            ReloadPages();
        }
        UpdateChrome();
        _status.Text = $"Using game files from {_game.Folder}: {_game.Songs.Count} songs, {_game.EventIds.Count} race events, {_game.Cars.Count} stock cars.";
    }

    private void UpdateFromGame()
    {
        if (_file is null)
        {
            return;
        }
        if (_game is null)
        {
            ChooseGameFolder();
            if (_game is null)
            {
                return;
            }
        }
        Ui.Commit(this);
        var game = _game;
        _file.UseGame(game);
        var songs = _file.Options.MissingSongs(game.SongPlays);
        var cars = _file.Stable.MissingStockCars(game.Cars);
        var custom = _file.Races.CustomCount;
        var lines = new List<string>();
        if (songs > 0)
        {
            lines.Add($"Add {songs} song{(songs == 1 ? "" : "s")} to the EA Trax playlist");
        }
        if (cars.Count > 0)
        {
            lines.Add($"Add {cars.Count} car{(cars.Count == 1 ? "" : "s")} to the stock car list: {string.Join(", ", cars.Select(c => c.Model))}");
        }
        var races = custom > 0 ? $"\n\nThis save already has {custom} custom race event{(custom == 1 ? "" : "s")}, listed under Races > Custom events." : "\n\nNew race events show up under Races > Custom events once the game has saved this profile with them installed.";
        if (lines.Count == 0)
        {
            ReloadPages();
            MessageBox.Show(this, $"This save already has every song and stock car from {game.Folder}.{races}", "Update save", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var console = _file.Map.Platform == SavePlatform.PC ? "" : "\n\nThese game files are from the PC version. Only use this on a console save if its game has the same mods.";
        var answer = MessageBox.Show(this, $"Update this save from {game.Folder}?\n\n- {string.Join("\n- ", lines)}\n\nYour own cars and progress stay as they are.{console}{races}", "Update save", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes)
        {
            return;
        }
        try
        {
            _file.Options.FitPlaylist(game.SongPlays);
            _file.Stable.RestoreStockCars(cars);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Update save", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        MarkDirty();
        ReloadPages();
        _status.Text = "Save updated from your game files. Press Ctrl+S to write it.";
        if (cars.Count > 0 && _file.Map.Platform == SavePlatform.PC && GameFolder.InstalledStamp(_file.Path) is { } stamp && stamp != _file.Career.StableStamp)
        {
            MatchCarList();
        }
    }

    private void ShowVerify()
    {
        if (_file is null)
        {
            return;
        }
        Ui.Commit(this);
        var r = _file.Verify();
        var pending = _dirty ? "\n\nYou have unsaved edits, so the checks below will pass again after saving." : "";
        MessageBox.Show(this, $"File header: {Pass(r.Header)}\nFile info: {Pass(r.Info)}\nProfile data: {Pass(r.Profile)}\nProfile MD5: {Pass(r.ProfileHash)}\nCareer block MD5: {Pass(r.GameplayHash)}{pending}", "Verify save", MessageBoxButtons.OK, r.AllValid ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private static string Pass(bool value) => value ? "OK" : "Mismatch";

    private bool SaveCurrent()
    {
        if (_file?.Path is null)
        {
            return SaveCurrentAs();
        }
        return WriteTo(_file.Path);
    }

    private bool SaveCurrentAs()
    {
        if (_file is null)
        {
            return false;
        }
        using var dialog = new SaveFileDialog { Title = "Save as", Filter = SaveFilter, FileName = Path.GetFileName(_file.Path) ?? _file.Career.ProfileName, InitialDirectory = Path.GetDirectoryName(_file.Path) ?? "", AddExtension = false };
        return dialog.ShowDialog(this) == DialogResult.OK && WriteTo(dialog.FileName);
    }

    private void ImportSave(ExportFormat format)
    {
        if (_file is null)
        {
            return;
        }
        Ui.Commit(this);
        var extension = format == ExportFormat.Json ? "json" : "xml";
        var label = extension.ToUpperInvariant();
        using var picker = new OpenFileDialog
        {
            Title = $"Import from {label}",
            Filter = $"{label} file (*.{extension})|*.{extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        try
        {
            var source = SaveImport.Load(picker.FileName);
            using var dialog = new ImportDialog(source, _file);
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            var report = _file.Import(source, dialog.Sections);
            MarkDirty();
            ReloadPages();
            _status.Text = "Imported. Press Ctrl+S to write it to the save.";
            var notes = report.Notes.Count > 0 ? "\n\n" + string.Join("\n", report.Notes) : "";
            MessageBox.Show(this, $"Import finished. Press Ctrl+S to write it to the save.{notes}", "Import", MessageBoxButtons.OK, report.Notes.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SaveFormatException or InvalidOperationException)
        {
            MessageBox.Show(this, $"{ex.Message}\n\nThe open save was not changed.", "Could not import", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            MessageBox.Show(this, "This file is missing data or has invalid values.\n\nThe open save was not changed.", "Could not import", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportSave(ExportFormat format)
    {
        if (_file is null)
        {
            return;
        }
        Ui.Commit(this);
        var extension = format == ExportFormat.Json ? "json" : "xml";
        var label = extension.ToUpperInvariant();
        using var dialog = new SaveFileDialog
        {
            Title = $"Export as {label}",
            Filter = $"{label} file (*.{extension})|*.{extension}",
            DefaultExt = extension,
            AddExtension = true,
            FileName = $"{_file.Career.ProfileName} {_file.PlatformName}.{extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        try
        {
            SaveExport.Write(_file, format, dialog.FileName);
            _status.Text = $"Exported {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Could not export", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public bool WriteTo(string path)
    {
        if (_file is null)
        {
            return false;
        }
        Ui.Commit(this);
        if (_file.Map.Platform == SavePlatform.PC && Process.GetProcessesByName("speed").Length > 0)
        {
            var answer = MessageBox.Show(this, "Most Wanted is running and may overwrite this save. Save anyway?", "Game is running", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                return false;
            }
        }
        try
        {
            var renameTo = GameFolder.RenameTarget(path, _file.OriginalAlias, _file.Career.ProfileName);
            if (renameTo is not null && !string.Equals(Path.GetDirectoryName(renameTo), Path.GetDirectoryName(Path.GetFullPath(path)), StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.GetDirectoryName(renameTo)))
            {
                throw new IOException($"A profile named {_file.Career.ProfileName} already exists.");
            }
            var backup = _file.Save(path, _backedUp.Add(path));
            if (!SaveFile.Open(path).Verify().AllValid)
            {
                throw new IOException("The written file failed its checks.");
            }
            var finalPath = renameTo is null ? path : GameFolder.MoveProfile(path, _file.Career.ProfileName);
            _file.MarkSavedAt(finalPath);
            _backedUp.Add(finalPath);
            _dirty = false;
            UpdateChrome();
            _status.Text = _file.ResignNotice ?? (backup is null ? $"Saved {finalPath}" : $"Saved. Original backed up to {Path.GetFileName(backup)}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SaveFormatException)
        {
            MessageBox.Show(this, ex.Message, "Could not save", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty)
        {
            return true;
        }
        var answer = MessageBox.Show(this, "Save changes to this profile?", AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return answer switch
        {
            DialogResult.Yes => SaveCurrent(),
            DialogResult.No => true,
            _ => false,
        };
    }

    private void MarkDirty()
    {
        _dirty = true;
        UpdateChrome();
    }

    private void ReloadPages()
    {
        foreach (var page in _pages)
        {
            page.Reload();
        }
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        var open = _file is not null;
        _save.Enabled = open;
        _saveAs.Enabled = open;
        _import.Enabled = open;
        _export.Enabled = open;
        _verify.Enabled = open;
        _match.Enabled = open && _file!.Map.Platform == SavePlatform.PC;
        _update.Enabled = open;
        Text = open ? $"{_file!.Career.ProfileName}{(_dirty ? " *" : "")} - {AppName}" : AppName;
        if (_tabs.Visible != open)
        {
            SuspendLayout();
            _summary.Visible = open;
            _tabs.Visible = open;
            _welcome.Visible = !open;
            Controls.SetChildIndex(_welcome, 0);
            Controls.SetChildIndex(_tabs, 1);
            Controls.SetChildIndex(_summary, 2);
            ResumeLayout(true);
        }
        if (open)
        {
            var save = _file!;
            var rival = GameData.Rivals.FirstOrDefault(r => r.Rank == save.Career.Rank);
            _sumProfile.Text = save.Career.ProfileName;
            _sumPlatform.Text = save.PlatformName;
            _sumRank.Text = rival is null ? "Prologue" : $"#{rival.Rank} {rival.Name}";
            _sumCash.Text = $"${save.Career.Cash:N0}";
            _sumBounty.Text = save.Stable.TotalBounty.ToString("N0");
            _sumCar.Text = save.Stable.Cars.FirstOrDefault(c => c.Handle == save.Career.CurrentCar)?.Name ?? "None";
        }
        _integrity.Text = open ? (_dirty ? "Unsaved changes" : _file!.FormatName) : "";
    }
}
