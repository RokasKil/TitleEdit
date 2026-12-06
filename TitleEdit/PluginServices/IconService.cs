using System;
using Dalamud.Interface.ManagedFontAtlas;
using TitleEdit.Utility;

namespace TitleEdit.PluginServices;

public class IconService : AbstractService
{
    public IFontHandle IconFont { get; private set; } = null!;

    public override void Init()
    {
        IconFont = Services.PluginInterface.UiBuilder.FontAtlas
            .NewDelegateFontHandle(e =>
                e.OnPreBuild(tk =>
                    tk.AddDalamudDefaultFont(Services.PluginInterface.UiBuilder.FontDefaultSizePx / GuiUtils.BaseFontSize * GuiUtils.IconSize)));
    }

    public override void Dispose()
    {
        IconFont?.Dispose();
    }
}