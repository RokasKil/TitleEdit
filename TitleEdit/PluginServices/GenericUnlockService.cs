using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Utility;
using Lumina.Excel;
using Newtonsoft.Json;
using TitleEdit.Utility;

namespace TitleEdit.PluginServices;

public abstract class GenericUnlockService<T>(string filePath) : AbstractService where T : struct, IExcelRow<T>
{
    protected HashSet<uint> UnlockedItems = [];

    protected IDebouncer SaveDebouncer = null!;

    public override void Init()
    {
        base.Init();
        SaveDebouncer = Services.Framework.CreateDebouncer(TimeSpan.FromMilliseconds(1), SaveData);
        Services.UnlockState.Unlock += OnUnlock;
        if (Services.ClientState.IsLoggedIn)
        {
            RefreshData();
        }
    }

    protected abstract bool IsUnlocked(T item);
    protected abstract string StringValue(T item);

    protected virtual void ItemUnlocked(T item)
    {
    }

    private void OnUnlock(RowRef rowRef)
    {
        if (rowRef.TryGetValue(out T item) && !UnlockedItems.Contains(item.RowId))
        {
            Services.Log.Verbose($"Unlocked {typeof(T).Name}: {StringValue(item)}");
            UnlockedItems.Add(item.RowId);
            ItemUnlocked(item);
            SaveDebouncer.Debounce();
        }
    }

    private void RefreshData()
    {
        if (Services.PlayerState.IsLoaded)
        {
            foreach (var item in Services.DataManager.GetExcelSheet<T>()!)
            {
                if (IsUnlocked(item))
                {
                    Services.Log.Verbose($"Found {typeof(T).Name}: {StringValue(item)}");
                    UnlockedItems.Add(item.RowId);
                }
            }
        }

        SaveDebouncer.Debounce();
    }


    public override void LoadData()
    {
        try
        {
            if (File.Exists(filePath))
            {
                UnlockedItems = JsonConvert.DeserializeObject<HashSet<uint>>(File.ReadAllText(filePath)) ?? [];
                Services.Log.Debug($"Loaded {UnlockedItems.Count} {typeof(T).Name}");
            }
        }
        catch (Exception e)
        {
            Services.Log.Error(e, e.Message);
        }
    }

    private void SaveData()
    {
        try
        {
            Services.Log.Debug($"Saving {typeof(T).Name}");
            FilesystemUtil.WriteAllTextSafe(filePath, JsonConvert.SerializeObject(UnlockedItems));
        }
        catch (Exception e)
        {
            Services.Log.Error(e, e.Message);
        }
    }


    public override void Dispose()
    {
        base.Dispose();
        SaveDebouncer?.Dispose();
        Services.UnlockState.Unlock -= OnUnlock;
    }
}