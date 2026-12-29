using System;
using System.IO;
using System.Runtime.InteropServices;
namespace XMEP.Issue {
 // Native Explorer folder picker. Windows handles New folder and Rename, including permissions and collisions.
 internal static class FolderPicker {
  [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")] class OpenDialog {}
  [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
  interface IFileDialog {
   [PreserveSig]int Show(IntPtr owner);
   void SetFileTypes(uint n,IntPtr specs);void SetFileTypeIndex(uint n);void GetFileTypeIndex(out uint n);
   void Advise(IntPtr ev,out uint cookie);void Unadvise(uint cookie);
   void SetOptions(uint flags);void GetOptions(out uint flags);
   void SetDefaultFolder(IShellItem item);void SetFolder(IShellItem item);void GetFolder(out IShellItem item);
   void GetCurrentSelection(out IShellItem item);
   void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string fileName);void GetFileName(out IntPtr fileName);
   void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
   void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string title);
   void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string title);
   void GetResult(out IShellItem item);
  }
  [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
  interface IShellItem {
   void BindToHandler(IntPtr bc,ref Guid handler,ref Guid iid,out IntPtr obj);
   void GetParent(out IShellItem item);
   void GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)]out string path);
  }
  [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
  static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItem item);
  const uint PickFolders=0x20,ForceFileSystem=0x40,PathMustExist=0x800,NoChangeDir=8,NoRecent=0x02000000;
  const int Cancel=unchecked((int)0x800704C7);
  static IFileDialog Create(string initial){
   var picker=(IFileDialog)new OpenDialog();
   IShellItem folder=null;
   try{
    picker.GetOptions(out uint flags);
    picker.SetOptions(flags|PickFolders|ForceFileSystem|PathMustExist|NoChangeDir|NoRecent);
    picker.SetTitle("Thư mục xuất   ·   Chọn thư mục và nhấn F2 để đổi tên");
    picker.SetOkButtonLabel("Chọn thư mục");
    var id=typeof(IShellItem).GUID;
    if(Directory.Exists(initial)&&SHCreateItemFromParsingName(Path.GetFullPath(initial),IntPtr.Zero,ref id,out folder)==0)picker.SetFolder(folder);
    return picker;
   }catch{Marshal.ReleaseComObject(picker);throw;}
   finally{if(folder!=null)Marshal.ReleaseComObject(folder);}
  }
  internal static string Select(IntPtr owner,string initial){
   var picker=Create(initial);IShellItem result=null;
   try{
    int status=picker.Show(owner);
    if(status==Cancel)return null;
    Marshal.ThrowExceptionForHR(status);
    picker.GetResult(out result);
    result.GetDisplayName(0x80058000,out string path);
    Rules.Require(Directory.Exists(path),"Thư mục vừa chọn không còn tồn tại.");
    return path;
   }finally{
    if(result!=null)Marshal.ReleaseComObject(result);
    Marshal.ReleaseComObject(picker);
   }
  }
 }
}
