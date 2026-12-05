Кадры и отчёты приёмки тикета 115 (мир переведён на решатель ManeuverTransitions), HEAD после
закрытия тикета. Сняты той же командой, что и эталон:

  bash .scratch/tools/evidence115.sh .scratch/shots/after-115

(перечень сценариев и команд — .scratch/shots/baseline-115/README.txt; там же хэши «до»).

Результат сравнения с .scratch/shots/baseline-115:
  - все 12 отчётов (*.txt: 4 консольных, 4 ironman, 4 проверки зонда) побайтно равны (cmp),
    коды возврата все 0 — хэши состояния мира и тексты отчётов не изменились;
  - settle.png и live.png побайтно равны эталону (SHA256 066a8c97c6375e04f5aeb44a01c5e9afba1c8dc714720804d73d6d7a8239e299);
  - сравнение с маской часов (.scratch/tools/diff111.py, маска 0,0–420,30): inside_mask=0 outside_mask=0;
    (.scratch/tools/diff112.py): diff=0 bbox=None — кадры идентичны и внутри маски, и вне её.
