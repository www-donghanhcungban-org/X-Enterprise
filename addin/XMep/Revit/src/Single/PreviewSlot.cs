using System;

namespace XMEP {
 // Access only from Revit's API thread. A new preview replaces the previous one.
 internal sealed class PreviewSlot {
  string token, document, element, command;
  int count;
  DateTime expires;

  internal void Clear() => token = null;
  internal string Issue(string doc, string uniqueId, int ends, DateTime now, string action = "XMEP_ExtendDuct") {
   command = action;
   document = doc;
   element = uniqueId;
   count = ends;
   expires = now.AddMinutes(10);
   return token = Guid.NewGuid().ToString("N");
  }
  internal bool Consume(string key, string doc, string uniqueId, int ends, DateTime now, string action = "XMEP_ExtendDuct") {
   if (token == null || token != key) return false;
   Clear();
   return now < expires && command == action && document == doc && element == uniqueId && count == ends;
  }
 }
}
