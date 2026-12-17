using System;
using Godot;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.UI;

public partial class AetherInGameHud
{
    private void BuildSelectedCitizenBar(int citIdx)
    {
        BuildSelectedCitizenActorInspector(citIdx);
    }
}
