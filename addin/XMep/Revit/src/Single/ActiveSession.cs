using System;

namespace XMEP {
 // Revit creates new managed wrappers between ExternalEvents. Document.Equals
 // identifies an open document even when the wrapper reference changes.
 internal sealed class ActiveSession<T> where T : class {
  T current;
  string id;
  internal string Resolve(T next, Func<T, bool> valid) {
   if (next == null) {
    current = null;
    id = null;
    return null;
   }
   if (current == null || !valid(current) || !current.Equals(next))
    id = Guid.NewGuid().ToString("N");
   current = next;
   return id;
  }
 }
}
