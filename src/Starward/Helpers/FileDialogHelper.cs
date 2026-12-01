using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Helpers;

internal static class FileDialogHelper
{

    public static async Task<string?> PickSingleFileAsync(WindowId parentWindow, params (string Name, string Extension)[] fileTypeFilter)
    {
        var picker = new FileOpenPicker(parentWindow)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        foreach (var filter in fileTypeFilter)
        {
            picker.FileTypeFilter.Add(filter.Extension);
        }
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }


    public static async Task<string?> PickSingleFileAsync(XamlRoot xamlRoot, params (string Name, string Extension)[] fileTypeFilter)
    {
        return await PickSingleFileAsync(xamlRoot.ContentIslandEnvironment.AppWindowId, fileTypeFilter);
    }


    public static async Task<List<string>> PickMultipleFilesAsync(WindowId parentWindow, params (string Name, string Extension)[] fileTypeFilter)
    {
        var picker = new FileOpenPicker(parentWindow)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        foreach (var filter in fileTypeFilter)
        {
            picker.FileTypeFilter.Add(filter.Extension);
        }
        IReadOnlyList<PickFileResult> files = await picker.PickMultipleFilesAsync();
        return files.Select(x => x.Path).ToList();
    }


    public static async Task<List<string>> PickMultipleFilesAsync(XamlRoot xamlRoot, params (string Name, string Extension)[] fileTypeFilter)
    {
        return await PickMultipleFilesAsync(xamlRoot.ContentIslandEnvironment.AppWindowId, fileTypeFilter);
    }


    public static async Task<string?> OpenSaveFileDialogAsync(WindowId parentWindow, string? fileName = null, params (string Name, string Extension)[] fileTypeFilter)
    {
        var picker = new FileSavePicker(parentWindow)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            picker.SuggestedFileName = fileName;
        }
        foreach (var filter in fileTypeFilter)
        {
            picker.FileTypeChoices.Add(filter.Name, new List<string> { filter.Extension });
        }
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }


    public static async Task<string?> OpenSaveFileDialogAsync(XamlRoot xamlRoot, string? fileName = null, params (string Name, string Extension)[] fileTypeFilter)
    {
        return await OpenSaveFileDialogAsync(xamlRoot.ContentIslandEnvironment.AppWindowId, fileName, fileTypeFilter);
    }


    public static async Task<string?> PickFolderAsync(WindowId parentWindow)
    {
        var picker = new FolderPicker(parentWindow)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
        };
        var file = await picker.PickSingleFolderAsync();
        return file?.Path;
    }


    public static async Task<string?> PickFolderAsync(XamlRoot xamlRoot)
    {
        return await PickFolderAsync(xamlRoot.ContentIslandEnvironment.AppWindowId);
    }



}
