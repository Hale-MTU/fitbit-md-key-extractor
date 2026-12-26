using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Extractor.Android;

namespace Extractor.Desktop.ViewModels;

/// <summary>The phone on the cable, and what to do while there is none.</summary>
public sealed partial class PhonePicker(Engine engine) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(Advice))]
    private AdbDevice? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeveral))]
    private IReadOnlyList<AdbDevice> _phones = [];

    public bool IsReady => Selected?.State == PhoneState.Ready;

    public bool HasSeveral => Phones.Count > 1;

    public string Advice => Selected switch
    {
        null => "No phone yet. Turn on USB debugging on the phone and connect it with its cable.",
        { State: PhoneState.Ready } phone => $"{phone.Name} is connected.",
        { State: PhoneState.Unauthorized } phone => $"{phone.Name} is connected. Unlock it, and allow USB debugging in the question it shows.",
        { State: PhoneState.NoPermission } => "A phone is connected, but Linux does not let you use it. Install your system's Android udev rules (often a package named android-udev), and connect it again.",
        { } phone => $"{phone.Name} does not answer. Unplug it and connect it again.",
    };

    public async Task LookAsync(CancellationToken ct)
    {
        var phones = await engine.PhonesAsync(ct);
        if (phones.SequenceEqual(Phones)) return;
        var chosen = phones.FirstOrDefault(phone => phone.Serial == Selected?.Serial) ?? phones.OrderBy(phone => phone.State).FirstOrDefault();
        Phones = phones;
        Selected = chosen;
    }
}
