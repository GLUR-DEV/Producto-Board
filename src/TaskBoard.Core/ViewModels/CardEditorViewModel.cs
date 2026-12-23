using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TaskBoard.Core.ViewModels;

/// <summary>ChangedElsewhere is only for medication, which is saved as a whole: ask before replacing the other change.</summary>
public enum SaveResult { Saved, Invalid, DeletedElsewhere, ChangedElsewhere }

/// <summary>One resource line in the editor.</summary>
public sealed partial class ResourceRow : ObservableObject
{
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWeb))] private ResourceKind _kind = ResourceKind.Web;

    /// <summary>Only web links can be opened on the phone.</summary>
    public bool IsWeb => Kind == ResourceKind.Web;
}

/// <summary>The editor for a card or a daily task, new or existing. Same rules and wording as the desktop dialog.</summary>
public sealed partial class CardEditorViewModel : ObservableObject
{
    private readonly BoardStore _store;
    private readonly CardRecord? _before;
    private readonly DateOnly _today;
    private readonly string _initial;
    private readonly BoardDocument _board;
    private string _suggestedFolder = "";

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _category = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private Priority _priority = Priority.Medium;
    [ObservableProperty] private DateTime? _dueDate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanPickDate))] private bool _isSameDay;
    [ObservableProperty] private string _gitHub = "";
    [ObservableProperty] private string _folder = "";
    [ObservableProperty] private bool _showMore;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _error = "";

    /// <param name="before">A snapshot of the card to edit, or null for a new one.</param>
    /// <param name="daily">Edits the daily task list, where every task is "Due today" on the day it is added.</param>
    public CardEditorViewModel(BoardStore store, CardRecord? before, DateOnly today, bool daily = false)
    {
        IsDaily = daily;
        (_store, _before, _today) = (store, before, today);
        _board = store.Snapshot();
        Categories = KnownCategories.ForPicker(_board);
        DueDate = (before?.DueDate ?? today).ToDateTime(TimeOnly.MinValue);
        if (before is not null)
        {
            (Title, Category, Priority, IsSameDay, GitHub) =
                (before.Title, before.Category, before.Priority, before.IsSameDay, before.GitHub);
            Folder = before.Folder;
            Description = before.Description.ReplaceLineEndings("\n");
            foreach (var r in before.Resources)
                Resources.Add(new ResourceRow { Label = r.Label, Address = r.Url, Kind = r.Kind });
        }
        if (daily) IsSameDay = true;
        Resources.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanAddResource));
        _initial = Signature();
    }

    public ObservableCollection<ResourceRow> Resources { get; } = [];
    public IReadOnlyList<string> Categories { get; }
    public bool IsNew => _before is null;
    public bool IsDaily { get; }

    /// <summary>"card" or "daily task", for titles, buttons and messages.</summary>
    public string Kind => IsDaily ? "daily task" : "card";
    public Guid? CardId => _before?.Id;
    public bool CanPickDate => !IsSameDay;
    public bool CanAddResource => Resources.Count < Limits.Resources;
    public bool HasError => Error.Length > 0;
    public bool HasChanges => Signature() != _initial;

    /// <summary>A same day card keeps the day it was created; anything else becomes due today.</summary>
    private DateOnly SameDayDate => _before is { IsSameDay: true } ? _before.DueDate : _today;

    partial void OnIsSameDayChanged(bool value)
    {
        if (value) DueDate = SameDayDate.ToDateTime(TimeOnly.MinValue);
    }

    // Typing in a field clears the message about it
    partial void OnTitleChanged(string value) => Error = "";
    partial void OnCategoryChanged(string value)
    {
        Error = "";
        // A new card takes over the folder of its category, until the person sets another
        if (_before is not null || Text(Folder) != _suggestedFolder) return;
        Folder = _suggestedFolder = ProjectFolder.ForCategory(_board, value);
    }

    partial void OnFolderChanged(string value) => Error = "";
    partial void OnGitHubChanged(string value) => Error = "";

    [RelayCommand]
    private void AddResource()
    {
        if (CanAddResource) Resources.Add(new ResourceRow());
    }

    [RelayCommand] private void RemoveResource(ResourceRow row) => Resources.Remove(row);
    [RelayCommand] private void ToggleMore() => ShowMore = !ShowMore;

    public SaveResult Save()
    {
        Error = "";
        if (string.IsNullOrWhiteSpace(Title)) return Fail("Please enter a title.");
        if (string.IsNullOrWhiteSpace(Category)) return Fail("Please choose or type a category.");

        var resources = new List<Resource>();
        foreach (var row in Resources)
        {
            string label = Text(row.Label), address = ResourceAddress.Clean(row.Address);
            if (label.Length == 0 && address.Length == 0) continue; // an empty line is simply ignored
            if (label.Length == 0) return FailMore("Give each resource link a label.");
            if (address.Length == 0) return FailMore("Give each resource link an address.");
            // The PC works out the kind from the address when it edits resources, so the two must agree
            if (row.Kind == ResourceKind.Web && !ResourceAddress.IsWeb(address))
                return FailMore(ResourceAddress.LooksLikePath(address)
                    ? "This is a file or folder path. Choose Path."
                    : "Use an http(s):// link for a web resource.");
            if (row.Kind == ResourceKind.Path && !ResourceAddress.LooksLikePath(address))
                return FailMore(ResourceAddress.IsWeb(address)
                    ? "This is a web link. Choose Web."
                    : "Use a full file or folder path (like C:\\Docs\\file.txt).");
            resources.Add(new Resource(label, address, row.Kind));
        }

        string gitHub = Text(GitHub);
        if (gitHub.Length > 0 && !GitHubRepo.IsValid(gitHub))
            return FailMore("GitHub must look like owner/repo (for example dotnet/winforms).");

        string folder = ResourceAddress.Clean(Folder);
        if (folder.Length > 0 && !ProjectFolder.IsValid(folder)) return FailMore(ProjectFolder.Invalid);

        var card = new CardRecord
        {
            Title = Text(Title),
            Category = Text(Category),
            Description = DescriptionToSave(),
            Resources = resources,
            GitHub = gitHub,
            Folder = folder,
            Priority = Priority,
            IsSameDay = IsSameDay,
            DueDate = IsSameDay ? SameDayDate : DueDate is { } due ? DateOnly.FromDateTime(due) : _today,
            Status = _before?.Status ?? CardStatus.Todo,
            CompletedDate = _before?.CompletedDate,
            DailySourceId = _before?.DailySourceId
        };
        if (_before is null) _ = IsDaily ? _store.AddDaily(card) : _store.AddCard(card);
        else if (!_store.Update(_before, card, IsDaily)) return SaveResult.DeletedElsewhere;
        _store.AddCategory(card.Category);
        return SaveResult.Saved;
    }

    /// <summary>
    /// Windows line breaks, because the PC's text box does not show a bare \n. Text that differs only in
    /// line breaks or outer spaces is returned as it was, so it does not count as an edit.
    /// </summary>
    private string DescriptionToSave()
    {
        static string Normal(string? text) => (text ?? "").Trim().ReplaceLineEndings("\r\n");
        string now = Normal(Description);
        return _before is not null && Normal(_before.Description) == now ? _before.Description : now;
    }

    private static string Text(string? value) => (value ?? "").Trim();

    private SaveResult Fail(string message)
    {
        Error = message;
        return SaveResult.Invalid;
    }

    private SaveResult FailMore(string message)
    {
        ShowMore = true;
        return Fail(message);
    }

    private string Signature() => System.Text.Json.JsonSerializer.Serialize(new
    {
        Title, Category, Description, Priority, DueDate, IsSameDay, GitHub, Folder,
        Rows = Resources.Where(r => Text(r.Label).Length + Text(r.Address).Length > 0)
            .Select(r => new { r.Label, r.Address, r.Kind })
    });
}
