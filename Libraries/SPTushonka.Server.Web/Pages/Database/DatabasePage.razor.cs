using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using SPTarkov.Server.Web.Components.Database;
using SPTarkov.Server.Web.Models.Database;
using SPTarkov.Server.Web.Services;
using SPTarkov.Server.Web.Services.DatabaseBrowser;

namespace SPTarkov.Server.Web.Pages.Database;

public partial class DatabasePage
{
    private const string AllFilterValues = "";

    // Builds faster than this would only make the overlay flash
    private static readonly TimeSpan _overlayDelay = TimeSpan.FromMilliseconds(150);

    [Inject]
    private DatabaseBrowserService BrowserService { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private WebLocalizationService WebLocalizationService { get; set; } = null!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = null!;

    [SupplyParameterFromQuery(Name = "table")]
    private string? TableQuery { get; set; }

    [SupplyParameterFromQuery(Name = "id")]
    private string? IdQuery { get; set; }

    private readonly Dictionary<string, string> _filterValues = [];
    private DatabaseTableDefinition _table = DatabaseTableDefinition.Empty;
    private IReadOnlyList<DatabaseRow> _filteredRows = [];
    private DatabaseRow? _selectedRow;
    private IReadOnlyList<DatabaseProperty> _selectedProperties = [];
    private IReadOnlyList<DatabaseRelation> _selectedRelations = [];
    private DatabaseTraderAssort? _selectedTraderAssort;
    private bool _isAssortOpen;
    private bool _isLoading = true;
    private bool _isAssortLoading;
    private bool _hasRendered;
    private int _queryVersion;
    private string? _loadError;
    private string _loadingTitle = string.Empty;
    private string _loadingMessage = string.Empty;
    private string _searchText = string.Empty;

    private ElementReference _workspace;
    private ElementReference _resizeHandle;
    private DatabaseBrowserTable? _tableComponent;
    private bool _isResizeReady;
    private bool _rowClicked;
    private string? _pendingScrollRowId;

    private string FilteredRowCountLabel
    {
        get { return _filteredRows.Count.ToString("N0", CultureInfo.CurrentCulture); }
    }

    protected override void OnInitialized()
    {
        _loadingTitle = L("database-loading-browser");
        _loadingMessage = L("database-preparing-tables");
        base.OnInitialized();
    }

    protected override async Task OnParametersSetAsync()
    {
        // The first load waits for the first render so the loading overlay is on screen while the table builds
        if (_hasRendered)
        {
            await ApplyQueryAsync();
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);

        if (firstRender)
        {
            _hasRendered = true;
            await ApplyQueryAsync();
            return;
        }

        if (_selectedRow is null)
        {
            _isResizeReady = false;
            return;
        }

        try
        {
            if (!_isResizeReady)
            {
                _isResizeReady = true;
                await using var module = await JsRuntime.InvokeAsync<IJSObjectReference>(
                    "import",
                    "./SPTarkov.Server.Web/js/database-browser.js"
                );
                await module.InvokeVoidAsync("initResize", _resizeHandle, _workspace);
            }

            if (_pendingScrollRowId is not null && _tableComponent is not null)
            {
                var rowId = _pendingScrollRowId;
                _pendingScrollRowId = null;
                await _tableComponent.ScrollToRowAsync(rowId);
            }
        }
        catch (JSDisconnectedException) { }
    }

    // Every table switch and row pick goes through the url, so links can be shared and the back button works
    private async Task ApplyQueryAsync()
    {
        var version = ++_queryVersion;
        var tableId = BrowserService.Tables.Any(table => table.Id == TableQuery) ? TableQuery! : DatabaseBrowserService.ItemsTableId;
        _isAssortOpen = false;

        if (tableId != _table.Id)
        {
            var name = BrowserService.Tables.First(table => table.Id == tableId).Name;
            var table = await RunWithOverlayAsync(
                () => BrowserService.GetTable(tableId),
                L("database-loading-browser"),
                string.Format(L("database-preparing-table"), name)
            );
            if (version != _queryVersion)
            {
                return;
            }

            if (table is null)
            {
                return;
            }

            _table = table;
            _searchText = string.Empty;
            UpdateFilteredRows();
        }

        var row = string.IsNullOrWhiteSpace(IdQuery) ? null : _table.Rows.FirstOrDefault(candidate => candidate.Id == IdQuery);

        if (row is null)
        {
            _selectedRow = null;
            _selectedProperties = [];
            _selectedRelations = [];
        }
        else if (!ReferenceEquals(row, _selectedRow))
        {
            var details = await RunWithOverlayAsync(
                () => new SelectedRowDetails(row.Properties, BrowserService.GetRelations(row.Id)),
                L("database-loading-record-details"),
                string.Format(L("database-preparing-row-properties"), row.Title)
            );
            if (version != _queryVersion || details is null)
            {
                return;
            }

            _selectedRow = row;
            _selectedProperties = details.Properties;
            _selectedRelations = details.Relations;

            // Scrolling to a clicked row would move it away from under the cursor
            _pendingScrollRowId = _rowClicked ? null : row.Id;
        }

        _rowClicked = false;

        _loadError = null;
        _isLoading = false;
        await InvokeAsync(StateHasChanged);
    }

    // The overlay cannot render while a build runs on the circuit's own thread
    private async Task<T?> RunWithOverlayAsync<T>(Func<T> build, string title, string message)
        where T : class
    {
        var task = Task.Run(build);

        if (await Task.WhenAny(task, Task.Delay(_overlayDelay)) != task)
        {
            _loadingTitle = title;
            _loadingMessage = message;
            _isLoading = true;
            await InvokeAsync(StateHasChanged);
        }

        try
        {
            return await task;
        }
        catch (Exception exception)
        {
            var error = GetLoadErrorMessage(exception);

            if (_table.Rows.Count == 0)
            {
                _loadError = error;
            }
            else
            {
                Snackbar.Add(error, Severity.Error);
            }

            return null;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void Navigate(string tableId, string? rowId, bool replace)
    {
        var uri = NavigationManager.GetUriWithQueryParameters(new Dictionary<string, object?> { ["table"] = tableId, ["id"] = rowId });
        NavigationManager.NavigateTo(uri, new NavigationOptions { ReplaceHistoryEntry = replace });
    }

    private async Task RefreshAsync()
    {
        var searchText = _searchText;
        BrowserService.Refresh();
        _table = DatabaseTableDefinition.Empty;
        _selectedRow = null;
        await ApplyQueryAsync();

        _searchText = searchText;
        UpdateFilteredRows();
        Snackbar.Add(L("database-refreshed"), Severity.Success);
    }

    private async Task OpenTraderAssort(DatabaseRow row)
    {
        if (row.Assort is null)
        {
            return;
        }

        _selectedTraderAssort = null;
        _isAssortOpen = true;
        _isAssortLoading = !row.Assort.IsValueCreated;
        _loadingMessage = string.Format(L("database-preparing-assort-items"), row.Title);
        await InvokeAsync(StateHasChanged);

        try
        {
            _selectedTraderAssort = await Task.Run(() => row.Assort.Value);
        }
        catch (Exception exception)
        {
            _isAssortOpen = false;
            Snackbar.Add(GetLoadErrorMessage(exception), Severity.Error);
        }
        finally
        {
            _isAssortLoading = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private void CloseTraderAssort()
    {
        _isAssortOpen = false;
        _isAssortLoading = false;
    }

    private async Task CopyAsync(string text)
    {
        try
        {
            await JsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", text);
            Snackbar.Add(L("database-copied"), Severity.Normal);
        }
        catch (JSException)
        {
            Snackbar.Add(L("database-copy-failed"), Severity.Warning);
        }
    }

    private static string GetLoadErrorMessage(Exception exception)
    {
        return exception.InnerException is null ? exception.Message : $"{exception.Message} {exception.InnerException.Message}";
    }

    private string L(string key)
    {
        return WebLocalizationService.GetText(key);
    }

    private sealed record SelectedRowDetails(IReadOnlyList<DatabaseProperty> Properties, IReadOnlyList<DatabaseRelation> Relations);
}
