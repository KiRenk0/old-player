using System.Runtime.InteropServices;

namespace OldPlayer.Core.Library;

/// <summary>Ask the Windows shell to recycle one file and veto a permanent deletion, even on a fixed drive.</summary>
public static class RecycleBin
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid iid, out nint item);

    // IFileOperation vtable order from shobjidl.h. Only the four methods we invoke need parameter declarations.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(); void Unadvise(); void SetOperationFlags(uint flags);
        void SetProgressMessage(); void SetProgressDialog(); void SetProperties(); void SetOwnerWindow();
        void ApplyPropertiesToItem(); void ApplyPropertiesToItems(); void RenameItem(); void RenameItems();
        void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
        void DeleteItem(nint item, IFileOperationProgressSink sink);
        void DeleteItems(); void NewItem(); void PerformOperations(); void GetAnyOperationsAborted(out int aborted);
    }

    [ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        void StartOperations(); void FinishOperations(int result);
        void PreRenameItem(uint flags, nint item, nint name); void PostRenameItem(uint flags, nint item, nint name, int result, nint created);
        void PreMoveItem(uint flags, nint item, nint dest, nint name); void PostMoveItem(uint flags, nint item, nint dest, nint name, int result, nint created);
        void PreCopyItem(uint flags, nint item, nint dest, nint name); void PostCopyItem(uint flags, nint item, nint dest, nint name, int result, nint created);
        [PreserveSig] int PreDeleteItem(uint flags, nint item);
        void PostDeleteItem(uint flags, nint item, int result, nint created);
        void PreNewItem(uint flags, nint dest, nint name); void PostNewItem(uint flags, nint dest, nint name, nint template, uint attrs, int result, nint created);
        void UpdateProgress(uint total, uint done); void ResetTimer(); void PauseTimer(); void ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class RecycleOnly : IFileOperationProgressSink
    {
        public bool Done { get; private set; }
        public int PreDeleteItem(uint flags, nint item) => (flags & 0x80) != 0 ? 0 : unchecked((int)0x80004004); // TSF_DELETE_RECYCLE_IF_POSSIBLE, else E_ABORT
        public void PostDeleteItem(uint flags, nint item, int result, nint created) => Done = result >= 0 && created != 0;
        public void StartOperations() { } public void FinishOperations(int result) { }
        public void PreRenameItem(uint flags, nint item, nint name) { } public void PostRenameItem(uint flags, nint item, nint name, int result, nint created) { }
        public void PreMoveItem(uint flags, nint item, nint dest, nint name) { } public void PostMoveItem(uint flags, nint item, nint dest, nint name, int result, nint created) { }
        public void PreCopyItem(uint flags, nint item, nint dest, nint name) { } public void PostCopyItem(uint flags, nint item, nint dest, nint name, int result, nint created) { }
        public void PreNewItem(uint flags, nint dest, nint name) { } public void PostNewItem(uint flags, nint dest, nint name, nint template, uint attrs, int result, nint created) { }
        public void UpdateProgress(uint total, uint done) { } public void ResetTimer() { } public void PauseTimer() { } public void ResumeTimer() { }
    }

    internal static void Send(string path)
    {
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException(Tr("只能回收普通文件", "Only regular files can be recycled"));
        var message = Tr("无法移入回收站", "Could not move the file to the recycle bin");
        IFileOperation? operation = null;
        nint item = 0;
        try
        {
            operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"), true)!)!;
            SHCreateItemFromParsingName(path, 0, new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), out item);
            var guard = new RecycleOnly();
            operation.SetOperationFlags(0x00080000 | 0x00100000 | 0x0400 | 0x0004 | 0x4000); // RECYCLEONDELETE, EARLYFAILURE, NOERRORUI, SILENT, WANTNUKEWARNING
            operation.DeleteItem(item, guard);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            if (aborted != 0 || !guard.Done || File.Exists(path)) throw new IOException(message);
        }
        catch (COMException e) { throw new IOException(message, e); }
        finally
        {
            if (item != 0) Marshal.Release(item);
            if (operation != null) Marshal.FinalReleaseComObject(operation);
        }
    }
}
