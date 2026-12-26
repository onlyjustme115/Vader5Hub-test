using Vader.App.Services;
using Vader.App.ViewModels;
using Vader.Core.Ipc;
using Vader.Core.PcSide;
using Vader.Protocol;

namespace Vader.Tests;

public sealed class PcPageTests
{
    private const int M2 = 19;
    private const int Slot = 1;
    private const int VkLeftShift = 0xA0;

    [Fact]
    public void A_paddle_set_to_a_keyboard_key_sends_only_itself_on_the_pad_and_stores_the_key_for_the_tray()
    {
        var (connection, shell, store) = Open();
        KeyRow m2 = shell.Editors.Buttons.Paddles.Single(r => r.Name == "M2");
        m2.TargetIndex = 1;
        Assert.Equal(4, new ProfileBlock(connection.Stored[BlockKind.Profile]).KeyTarget(M2));

        m2.KindIndex = (int)KeyKind.Keyboard;
        Assert.True(m2.Capturing);
        // The pad's mapping was reset and nothing is bound yet: the row still waits for the key.
        Assert.True(m2.IsKeyboard);
        m2.CaptureCommand.Execute(VkLeftShift);

        Assert.Equal(M2, new ProfileBlock(connection.Stored[BlockKind.Profile]).KeyTarget(M2));
        Assert.Equal([new PcBinding(M2, PcTarget.Key, VkLeftShift)], store.Stored.Profile(Slot).Bindings);
        Assert.Equal("Shift", m2.KeyLabel);
        Assert.True(m2.ByPc);
    }

    [Fact]
    public void A_mouse_button_follows_the_list_and_going_back_to_the_pad_removes_the_binding()
    {
        var (_, shell, store) = Open();
        KeyRow m2 = shell.Editors.Buttons.Paddles.Single(r => r.Name == "M2");

        m2.KindIndex = (int)KeyKind.Mouse;
        m2.MouseIndex = (int)MouseButton.Right;
        Assert.Equal([new PcBinding(M2, PcTarget.Mouse, (int)MouseButton.Right)], store.Stored.Profile(Slot).Bindings);

        m2.KindIndex = (int)KeyKind.Pad;
        Assert.Empty(store.Stored.Profile(Slot).Bindings);
    }

    [Fact]
    public void Choosing_a_macro_opens_the_macros_page_on_a_new_macro_for_that_key()
    {
        var (connection, shell, _) = Open();
        connection.Stored[BlockKind.Macros] = MacroBlob.Build(MacroSet.Empty);
        KeyRow a = shell.Editors.Buttons.Standard.Single(r => r.Name == "A");

        a.KindIndex = (int)KeyKind.Macro;

        Assert.Equal(ShellPage.Macros, shell.Page);
        Assert.Equal(4, shell.Editors.Macros.Selected!.Key);
        Assert.True(shell.Editors.Macros.Dirty);
        Assert.DoesNotContain(connection.Sent, r => r is { Kind: RequestKind.WriteBlock, Block: BlockKind.Macros });
    }

    [Fact]
    public void A_stored_binding_and_a_macro_show_as_their_kinds()
    {
        var store = new MemoryPcStore(PcSettings.Default.WithProfile(Slot, new PcProfile([new PcBinding(M2, PcTarget.Mouse, 1)], new GyroMouse())));
        var (connection, shell, _) = Open(store);
        new ProfileBlock(connection.Stored[BlockKind.Profile]).SetKeyMacro(18);
        shell.Page = ShellPage.Sticks;
        shell.Page = ShellPage.Buttons;

        Assert.True(shell.Editors.Buttons.Paddles.Single(r => r.Name == "M2").IsMouse);
        Assert.True(shell.Editors.Buttons.Paddles.Single(r => r.Name == "M1").IsMacro);
        Assert.Equal(4, shell.Editors.Buttons.Standard.Single(r => r.Name == "A").Kinds.Count);
    }

    [Fact]
    public void A_standard_button_can_be_assigned_a_keyboard_key_and_returned_to_pad()
    {
        var (connection, shell, store) = Open();
        KeyRow a = shell.Editors.Buttons.Standard.Single(r => r.Name == "A");

        a.KindIndex = (int)KeyKind.Keyboard;
        Assert.True(a.Capturing);
        Assert.Equal(4, new ProfileBlock(connection.Stored[BlockKind.Profile]).KeyTarget(4));
        a.CaptureCommand.Execute(VkLeftShift);

        Assert.Equal(0xFE, connection.Stored[BlockKind.Profile][25]);
        Assert.Equal([new PcBinding(4, PcTarget.Key, VkLeftShift)], PcSettings.Parse(store.Stored.ToJson()).Profile(Slot).Bindings);
        shell.Page = ShellPage.Sticks;
        shell.Page = ShellPage.Buttons;
        Assert.True(a.IsKeyboard);
        a.KindIndex = (int)KeyKind.Pad;
        Assert.Equal(4, new ProfileBlock(connection.Stored[BlockKind.Profile]).KeyTarget(4));
        Assert.Empty(store.Stored.Profile(Slot).Bindings);
    }

    [Fact]
    public void A_standard_button_can_be_assigned_a_mouse_button()
    {
        var (connection, shell, store) = Open();
        KeyRow a = shell.Editors.Buttons.Standard.Single(r => r.Name == "A");
        a.KindIndex = (int)KeyKind.Mouse;
        a.MouseIndex = (int)MouseButton.Right;

        Assert.Equal(0xFE, connection.Stored[BlockKind.Profile][25]);
        Assert.Equal([new PcBinding(4, PcTarget.Mouse, (int)MouseButton.Right)], store.Stored.Profile(Slot).Bindings);
        shell.Page = ShellPage.Sticks;
        shell.Page = ShellPage.Buttons;
        Assert.True(a.IsMouse);
    }

    [Fact]
    public void A_space_station_keyboard_mapping_can_be_reassigned()
    {
        var (connection, shell, store) = Open();
        connection.Stored[BlockKind.Profile][25] = 0xFE;
        shell.Page = ShellPage.Sticks;
        shell.Page = ShellPage.Buttons;
        KeyRow a = shell.Editors.Buttons.Standard.Single(r => r.Name == "A");
        Assert.False(a.Usable);
        Assert.Equal(4, a.Kinds.Count);

        a.KindIndex = (int)KeyKind.Keyboard;
        a.CaptureCommand.Execute(VkLeftShift);

        Assert.Equal(0xFE, connection.Stored[BlockKind.Profile][25]);
        Assert.Equal([new PcBinding(4, PcTarget.Key, VkLeftShift)], store.Stored.Profile(Slot).Bindings);
    }

    private static (FakeConnection, ShellViewModel, MemoryPcStore) Open(MemoryPcStore? store = null)
    {
        store ??= new MemoryPcStore();
        var (connection, _) = EditorTests.Open();
        var shell = new ShellViewModel(connection, UiTexts.Polish, null, now: () => EditorTests.Now, pcStore: store) { Page = ShellPage.Buttons };
        return (connection, shell, store);
    }
}
