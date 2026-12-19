using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KantanConverter.App.Localization;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Inputs;
using KantanConverter.Core.Pages;
using Microsoft.Win32;

namespace KantanConverter.App.ViewModels;

/// <summary>
/// Page editor for images → PDF and PDF merge / edit. All edits go through <see cref="PageList"/> (undo / redo);
/// <see cref="Pages"/> mirrors it for the view, reusing tile view models so thumbnails survive reordering.
/// </summary>
public sealed partial class PageEditorViewModel : ObservableObject
{
    readonly IConverter _converter;
    readonly PageList _list = new();
    readonly Dictionary<Guid, PageThumbViewModel> _tiles = [];
    readonly Dictionary<string, InputFile> _files = new(StringComparer.OrdinalIgnoreCase);
    readonly Func<IConverter, IReadOnlyList<InputFile>, PdfBuildOptions, Task> _create;
    readonly Action _back;

    public PageEditorViewModel(IConverter converter, ThumbnailService thumbnails,
        Func<IConverter, IReadOnlyList<InputFile>, PdfBuildOptions, Task> create, Action back)
    {
        _converter = converter;
        Thumbnails = thumbnails;
        _create = create;
        _back = back;
        Title = converter.DisplayName;
        ShowImageLayout = converter.InputKinds.Contains(KantanConverter.Core.Formats.FileKind.Image);
        ImagesPerPage = 1;
        Pages = [];
        FileName = "";
        Notice = "";
        PageCountText = "";
        _list.Changed += (_, _) => Sync();
    }

    public ThumbnailService Thumbnails { get; }
    public string Title { get; }
    /// <summary>Replaced as a whole on the first load (adding a thousand tiles one by one is slow), then edited in place.</summary>
    [ObservableProperty] public partial ObservableCollection<PageThumbViewModel> Pages { get; private set; }

    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string Notice { get; private set; }
    [ObservableProperty] public partial string PageCountText { get; private set; }
    [ObservableProperty] public partial string FileName { get; set; }
    [ObservableProperty] public partial bool UseA4 { get; set; }

    /// <summary>Images can be put several to a page (not for PDF-only editing).</summary>
    public bool ShowImageLayout { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMultiPerPage))]
    public partial int ImagesPerPage { get; set; }

    [ObservableProperty] public partial bool Landscape { get; set; }

    /// <summary>Several images per page: A4 is fixed and the orientation can be chosen.</summary>
    public bool IsMultiPerPage => ImagesPerPage > 1;

    PdfLayout Layout => new(UseA4 ? PdfPageSize.A4 : PdfPageSize.Original, ImagesPerPage,
        Landscape ? PdfOrientation.Landscape : PdfOrientation.Portrait);

    partial void OnImagesPerPageChanged(int value) => UpdatePageCount();

    List<Guid> Selected => Pages.Where(p => p.IsSelected).Select(p => p.Id).ToList();
    bool HasSelection => Pages.Any(p => p.IsSelected);

    /// <summary>Loads the first files. A file that can't be opened is reported and skipped.</summary>
    public async Task LoadAsync(IReadOnlyList<InputFile> files)
    {
        IsLoading = true;
        try
        {
            var (pages, errors) = await CreatePagesAsync(files);
            _list.Reset(pages);
            if (files.Count > 0)
                FileName = PdfComposeConverter.DefaultName(_converter, files[0].Path) ?? Path.GetFileNameWithoutExtension(files[0].Path);
            Notice = string.Join(Environment.NewLine, errors);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Adds dropped or picked files at the end (undoable).</summary>
    public async Task AddPathsAsync(IEnumerable<string> paths)
    {
        IsLoading = true;
        try
        {
            var collected = await InputCollector.CollectAsync(paths, includeSubfolders: true);
            var usable = collected.Where(f => _converter.CanAccept(f.Format)).ToList();
            var (pages, errors) = await CreatePagesAsync(usable);
            _list.Insert(pages);
            var skipped = collected.Count - usable.Count;
            if (skipped > 0) errors.Insert(0, Strings.Format("Editor_Skipped", skipped));
            Notice = string.Join(Environment.NewLine, errors);
        }
        finally
        {
            IsLoading = false;
        }
    }

    async Task<(List<PageItem> Pages, List<string> Errors)> CreatePagesAsync(IReadOnlyList<InputFile> files)
    {
        var pages = new List<PageItem>();
        var errors = new List<string>();
        foreach (var file in files)
        {
            try
            {
                pages.AddRange(await PageFactory.CreateAsync([file]));
                _files[file.Path] = file;
            }
            catch (ConversionException e)
            {
                errors.Add(e.Message);
            }
        }
        return (pages, errors);
    }

    /// <summary>Moves the selected pages before the page now at <paramref name="insertIndex"/> (drag &amp; drop).</summary>
    public void MoveSelectedTo(int insertIndex) => _list.MoveTo(Selected, insertIndex);

    public void SelectOnly(PageThumbViewModel tile)
    {
        foreach (var p in Pages) p.IsSelected = p == tile;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void RotateLeft() => _list.Rotate(Selected, -90);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void RotateRight() => _list.Rotate(Selected, 90);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void Delete() => _list.Remove(Selected);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void MoveEarlier() => _list.Step(Selected, -1);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    void MoveLater() => _list.Step(Selected, +1);

    bool CanUndo() => _list.CanUndo;
    bool CanRedo() => _list.CanRedo;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    void Undo() => _list.Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    void Redo() => _list.Redo();

    [RelayCommand]
    async Task AddFilesAsync()
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = Strings.Get("Editor_AddFiles") };
        if (dialog.ShowDialog() == true) await AddPathsAsync(dialog.FileNames);
    }

    bool CanCreate() => _list.Items.Count > 0 && !IsLoading;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    async Task CreateAsync()
    {
        var inputs = _list.Items.Select(p => p.Source.Path).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => _files[path]).ToList();
        var options = new PdfBuildOptions
        {
            Pages = _list.Items,
            PageSize = UseA4 ? PdfPageSize.A4 : PdfPageSize.Original,
            ImagesPerPage = ShowImageLayout ? ImagesPerPage : 1,
            Orientation = Layout.Orientation,
            FileName = FileName,
        };
        await _create(_converter, inputs, options);
    }

    [RelayCommand]
    void Back() => _back();

    partial void OnIsLoadingChanged(bool value) => CreateCommand.NotifyCanExecuteChanged();

    /// <summary>Mirrors the page list into <see cref="Pages"/> with minimal moves, so the view keeps its tiles.</summary>
    void Sync()
    {
        var items = _list.Items;
        if (Pages.Count == 0 && items.Count > 0)
        {
            var tiles = new List<PageThumbViewModel>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var tile = new PageThumbViewModel(items[i], Thumbnails, OnSelectionChanged);
                tile.Update(items[i], i + 1);
                _tiles[tile.Id] = tile;
                tiles.Add(tile);
            }
            Pages = new ObservableCollection<PageThumbViewModel>(tiles);
            AfterSync(items.Count);
            return;
        }

        var ids = items.Select(i => i.Id).ToHashSet();
        for (var i = Pages.Count - 1; i >= 0; i--)
        {
            if (ids.Contains(Pages[i].Id)) continue;
            Pages[i].SetVisible(false);
            _tiles.Remove(Pages[i].Id);
            Pages.RemoveAt(i);
        }
        for (var i = 0; i < items.Count; i++)
        {
            if (!_tiles.TryGetValue(items[i].Id, out var tile))
            {
                tile = new PageThumbViewModel(items[i], Thumbnails, OnSelectionChanged);
                _tiles[tile.Id] = tile;
                Pages.Insert(i, tile);
            }
            else if (!ReferenceEquals(Pages[i], tile))
            {
                Pages.Move(Pages.IndexOf(tile), i);
            }
            tile.Update(items[i], i + 1);
        }
        AfterSync(items.Count);
    }

    void AfterSync(int count)
    {
        UpdatePageCount();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        CreateCommand.NotifyCanExecuteChanged();
        OnSelectionChanged();
    }

    /// <summary>"3 ページ", or "7 枚 → 2 ページ" when several images share a page.</summary>
    void UpdatePageCount()
    {
        var items = _list.Items;
        PageCountText = IsMultiPerPage && ShowImageLayout
            ? Strings.Format("Editor_PageCountLayout", items.Count, Layout.CountPages(items))
            : Strings.Format("Editor_PageCount", items.Count);
    }

    void OnSelectionChanged()
    {
        RotateLeftCommand.NotifyCanExecuteChanged();
        RotateRightCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        MoveEarlierCommand.NotifyCanExecuteChanged();
        MoveLaterCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Releases every thumbnail (editor closed).</summary>
    public void ReleaseThumbnails()
    {
        foreach (var p in Pages) p.SetVisible(false);
    }
}
