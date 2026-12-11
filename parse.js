// Matches e.g. "[INFO Client 4836] : Name (Class) is now level 42".
// Anchored on the "] : " prefix so chat lines ("] #Name: ...") can't match.
// Class can contain spaces in PoE2 ("Gemling Legionnaire").
const LEVEL_UP = /\[INFO Client \d+\] : (\S+) \(([^)]+)\) is now level (\d+)\s*$/;

export function parseLevelUp(line) {
  const m = LEVEL_UP.exec(line);
  return m ? { name: m[1], cls: m[2], level: Number(m[3]) } : null;
}
