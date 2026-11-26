import io, sys

src = r"C:\Users\Georgiy\dsh_workspace\KosmoBoy"
patch_path = r"%TEMP%\sim89.patch"
import os
patch_path = os.path.expandvars(patch_path)

lines = io.open(patch_path, encoding="utf-8-sig").read().splitlines()
# header: lines before first @@
first = next(i for i, l in enumerate(lines) if l.startswith("@@"))
header = lines[:first]
body = lines[first:]
hunks = []
cur = [body[0]]
for l in body[1:]:
    if l.startswith("@@"):
        hunks.append(cur)
        cur = [l]
    else:
        cur.append(l)
hunks.append(cur)

assert len(hunks) == 21, len(hunks)

drop = {0, 1, 2, 3, 4, 5, 6, 19}

hunk18 = [
    "@@ -2240,10 +2240,10 @@ public sealed class Simulation",
    "             angleRad += Math.PI;",
    "         }",
    " ",
    "-        return ShipDynamics.NormalizeAngle(angleRad);",
    "+        return (ShipDynamics.NormalizeAngle(angleRad), angularRateRadPerSec);",
    "     }",
    " ",
    "     /// <summary>Ближайшее внутреннее событие: время приказа или смена фазы маневра; +∞ — событий нет.</summary>",
    "     private double NextInternalEventTime()",
    "     {",
    "         var next = double.PositiveInfinity;",
]

out = list(header)
for i, h in enumerate(hunks):
    if i in drop:
        continue
    if i == 18:
        out.extend(hunk18)
    else:
        out.extend(h)

dst = os.path.expandvars(r"%TEMP%\sim89_filtered.patch")
io.open(dst, "w", encoding="utf-8", newline="\n").write("\n".join(out) + "\n")
print("written", dst, "hunks kept:", 21 - len(drop))
