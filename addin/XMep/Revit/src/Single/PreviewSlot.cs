using System;

namespace XMEP {
 // Access only from Revit's API thread. A new preview replaces the previous one.
 internal sealed class PreviewSlot {
  string token, document, element;
  int count;
  DateTime expires;

  internal void Clear() => token = null;
  internal string Issue(string doc, string uniqueId, int ends, DateTime now) {
   document = doc;
   element = uniqueId;
   count = ends;
   expires = now.AddMinutes(10);
   return token = Guid.NewGuid().ToString("N");
  }
  internal bool Consume(string key, string doc, string uniqueId, int ends, DateTime now) {
   if (token == null || token != key) return false;
   Clear();
   return now < expires && document == doc && element == uniqueId && count == ends;
  }
 }
}
