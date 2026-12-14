using SPTarkov.Server.Web.Models.Database;

namespace SPTarkov.Server.Web.Pages.Database;

public partial class DatabasePage
{
    private void UpdateFilteredRows()
    {
        var rows = _table.Rows.AsEnumerable();

        foreach (var filter in _table.Filters)
        {
            var value = GetFilterValue(filter.Id);
            if (!string.IsNullOrWhiteSpace(value))
            {
                rows = rows.Where(row => filter.Matches?.Invoke(row, value) ?? filter.GetValue(row) == value);
            }
        }

        if (!string.IsNullOrWhiteSpace(_searchText))
        {
            var searchText = _searchText.Trim();
            rows = rows.Where(row =>
                row.Id.Contains(searchText, StringComparison.OrdinalIgnoreCase)
                || row.SearchText.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            );
        }

        _filteredRows = rows.ToList();
    }

    private string GetFilterValue(string filterId)
    {
        return _filterValues.GetValueOrDefault(GetFilterKey(_table.Id, filterId), AllFilterValues);
    }

    private Task SetFilterValue(string filterId, string value)
    {
        _filterValues[GetFilterKey(_table.Id, filterId)] = value;
        UpdateFilteredRows();
        return InvokeAsync(StateHasChanged);
    }

    private void OnSearchChanged(string? searchText)
    {
        _searchText = searchText ?? string.Empty;
        UpdateFilteredRows();
    }

    private static string GetFilterKey(string tableId, string filterId)
    {
        return $"{tableId}:{filterId}";
    }

    private void OnTableChanged(string tableId)
    {
        Navigate(tableId, null, replace: false);
    }

    private void SelectRow(DatabaseRow row)
    {
        _rowClicked = true;
        Navigate(_table.Id, row.Id, replace: true);
    }

    private void CloseDetails()
    {
        Navigate(_table.Id, null, replace: true);
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;

        foreach (var key in _filterValues.Keys.Where(key => key.StartsWith($"{_table.Id}:", StringComparison.Ordinal)).ToList())
        {
            _filterValues.Remove(key);
        }

        UpdateFilteredRows();
    }
}
