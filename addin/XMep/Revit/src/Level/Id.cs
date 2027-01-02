namespace XMEP.DoiLevel {
 public static partial class Rebase {
  internal static long IdNumber(Autodesk.Revit.DB.ElementId id) {
#if R22
    return id.IntegerValue;
#else
    return id.Value;
#endif
  }
 }
}
