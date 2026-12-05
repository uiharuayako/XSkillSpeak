using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using XSkillSpeak.Core;

namespace XSkillSpeak;

internal readonly record struct NativeSkillEvent(TriggerTiming Timing, uint ActionId, ActionConfirmation Confirmation = default);

internal sealed unsafe class NativeActions : IDisposable
{
    private readonly ActionEventQueue<NativeSkillEvent> pending = new();
    private readonly Hook<ActionEffectHandler.Delegates.Receive> receive;
    private readonly Hook<ActionManager.Delegates.UseAction> useAction;
    public volatile bool CaptureAttempts;

    public NativeActions(IGameInteropProvider interop)
    {
        receive = interop.HookFromAddress<ActionEffectHandler.Delegates.Receive>(
            ActionEffectHandler.Addresses.Receive.Value, Receive);
        try
        {
            useAction = interop.HookFromAddress<ActionManager.Delegates.UseAction>(
                ActionManager.Addresses.UseAction.Value, UseAction);
            try
            {
                receive.Enable();
                useAction.Enable();
            }
            catch
            {
                useAction.Dispose();
                throw;
            }
        }
        catch
        {
            receive.Dispose();
            throw;
        }
    }

    private void Receive(uint casterId, Character* caster, Vector3* targetPosition, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        var confirmation = header is null ? default : new ActionConfirmation(casterId, header->ActionType,
            header->ActionId, header->SourceSequence, header->GlobalSequence);
        receive.Original(casterId, caster, targetPosition, header, effects, targets);
        if (confirmation.ActionType == 1 && confirmation.SourceSequence != 0)
            pending.Enqueue(new(TriggerTiming.Confirmed, confirmation.ActionId, confirmation));
    }

    private bool UseAction(ActionManager* manager, ActionType actionType, uint actionId, ulong targetId,
        uint extraParam, ActionManager.UseActionMode mode, uint comboRouteId, bool* outAreaTargeted)
    {
        if (CaptureAttempts && ActionAttempts.Accept((byte)actionType, actionId, (byte)mode))
        {
            var adjusted = manager->GetAdjustedActionId(actionId);
            pending.Enqueue(new(TriggerTiming.Attempted, adjusted != 0 ? adjusted : actionId));
        }

        return useAction.Original(manager, actionType, actionId, targetId, extraParam, mode, comboRouteId, outAreaTargeted);
    }

    public IEnumerable<NativeSkillEvent> ReadFrame() => pending.ReadFrame();
    public void Clear() => pending.Clear();

    public void Dispose()
    {
        useAction.Dispose();
        receive.Dispose();
        pending.Clear();
    }
}

internal sealed unsafe class NativeCommands : ICommandSink
{
    public void RunMacro(string[] lines)
    {
        var shell = RaptureShellModule.Instance();
        if (shell is null || shell->IsTextCommandUnavailable)
            throw new InvalidOperationException("The game's macro channel is unavailable.");
        if (shell->MacroLocked)
            throw new InvalidOperationException("The game's macro channel is occupied.");

        RaptureMacroModule.Macro macro = default;
        macro.Name.Ctor();
        var constructed = 0;
        try
        {
            var entries = macro.Lines;
            for (var i = 0; i < entries.Length; i++)
            {
                entries[i].Ctor();
                constructed++;
                if (i < lines.Length) entries[i].SetString(lines[i]);
            }

            // The shell copies the name and macro lines into its own execution state.
            shell->ExecuteMacro(&macro);
        }
        finally
        {
            for (var i = 0; i < constructed; i++) macro.Lines[i].Dtor();
            macro.Name.Dtor();
        }
    }

    public void EnterChat(string line)
    {
        var ui = UIModule.Instance();
        if (ui is null) throw new InvalidOperationException("The game's chat input is unavailable.");

        Utf8String message = default;
        message.Ctor();
        try
        {
            message.SetString(line);
            ui->ProcessChatBoxEntry(&message, saveToHistory: false);
        }
        finally { message.Dtor(); }
    }
}
