using System.Collections.Generic;
using System.IO;
using Lumina.Excel.Sheets;
using TitleEdit.Utility;

namespace TitleEdit.PluginServices
{
    public class MountService() : GenericUnlockService<Mount>(Path.Join(ConfigurationService.GetBaseConfigDirectory().CreateSubdirectory(PersistanceConsts.DataFolder).FullName, PersistanceConsts.MountsName))
    {
        public IReadOnlySet<uint> Mounts => UnlockedItems;


        public override void LoadData()
        {
            base.LoadData();
            UnlockedItems.Add(0);
        }

        protected override bool IsUnlocked(Mount item) => Services.UnlockState.IsMountUnlocked(item);
        protected override string StringValue(Mount item) => item.Singular.ToString();
    }
}