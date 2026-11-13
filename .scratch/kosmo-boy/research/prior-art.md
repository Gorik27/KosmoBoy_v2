# Prior art: как соседние игры и библиотеки решают орбиты, время и бой

Тикет: 11. Дата сбора: 13.11.2026. Назначение: обзор поля для KosmoBoy — 2D-симулятора космического боя в жёсткой НФ с межпланетным масштабом, ускорением времени, конечным топливом и ракетами.

## Метод и оговорки

Собраны только первоисточники: официальная документация и вики разработчиков, исходный код, статьи авторов, первые лица (страницы Steam, написанные разработчиками), официальные форумы.

Оговорки о доступе:

- Официальная вики NEBULOUS: Fleet Command (Hooded Horse) закрыта защитой Cloudflare: страницы не отдавались напрямую. Цитаты ниже приведены по индексированному тексту этих же страниц; ссылка всегда указывает на официальную страницу вики.
- Полные правила Attack Vector: Tactical — платный PDF. В открытом доступе только вводный туториал, поэтому часть утверждений помечена «не подтверждено».
- Сайт Orbiter (`orbit.medphys.ucl.ac.uk`) не отвечал; руководство и статью автора читал через Wayback Machine.
- PDF-файлы инструмент извлекает только как текст в поисковой выдаче, поэтому длинные PDF цитируются по фрагментам.

Пометка «не подтверждено» означает: факт не удалось сверить с первоисточником.

## 1. Орбитальная модель и точность

### Kerbal Space Program

- KSP использует сферы влияния (sphere of influence, SOI): вокруг каждого небесного тела задана сфера, внутри которой оно считается единственным источником гравитации; это упрощает задачу n тел до задачи одного тела. Радиус SOI: `r_SOI = a * (m/M)^(2/5)`, где `a` — большая полуось орбиты меньшего тела, `m` и `M` — массы. [KSP Wiki: Sphere of influence](https://wiki.kerbalspaceprogram.com/wiki/Sphere_of_influence)
- Иерархия SOI: луны → планеты → звезда; влияние всех остальных тел игнорируется. Траектории тел заданы заранее («на рельсах»), физика к небесным телам не применяется. [KSP Wiki: Sphere of influence](https://wiki.kerbalspaceprogram.com/wiki/Sphere_of_influence)
- Прямое следствие: точек Лагранжа в игре нет, а траектории имеют «согласованную кривизну», потому что их нельзя возмутить сменой источников гравитации. Отдельно отмечены артефакты чисел с плавающей точкой, из-за которых расчёт «дрожит». [KSP Wiki: Sphere of influence](https://wiki.kerbalspaceprogram.com/wiki/Sphere_of_influence)
- Патчед-коники (patched conics) — это математическая основа такого подхода: орбита аппроксимируется коническими сечениями, которые «сшиваются» на границах SOI. Разработчик KSP прямо называет оценку траектории «patch conics estimation». [Devnote Tuesday: Smooth Transitions](https://kerbaldevteam.tumblr.com/post/114526520371/devnote-tuesday-smooth-transitions)
- Ошибка перехода между SOI: при переходе на высокой скорости времени итоговая орбита может заметно отличаться от предсказанной. Разработчик объясняет это не точностью оценки и не числами с плавающей точкой, а кодом смены системы отсчёта, который старее системы патчед-коников. [Devnote Tuesday: Smooth Transitions](https://kerbaldevteam.tumblr.com/post/114526520371/devnote-tuesday-smooth-transitions)

### Orbiter

- Orbiter — симулятор на ньютоновской механике; «игровая площадка» — Солнечная система с основными телами: Солнце, планеты, луны. [Руководство Orbiter (PDF, Wayback)](https://web.archive.org/web/20070806140823/http://orbit.medphys.ucl.ac.uk/download/Orbiter.pdf)
- Возмущения в Orbiter: динамическое подключение гравитационных источников от нескольких тел Солнечной системы (это позволяет моделировать орбиты у точек Лагранжа), несферичность гравитационных полей через разложение по сферическим гармоникам, гравитационный градиентный момент, задаваемое пользователем давление излучения (солнечный парус). [Spacecraft Simulation and Visualisation with Orbiter 2006 (статья автора)](http://orbit.medphys.ucl.ac.uk/press/orbiter2006.pdf)
- Формула потенциальной функции в статье: `U(r) = Σ_n GM_n / |r - r_n|` по всем телам, для которых `GM_n / |r - r_n| > U_0`. То есть «сфера влияния» реализована не как переключение, а как порог отсечения слабых источников. [Spacecraft Simulation and Visualisation with Orbiter 2006](http://orbit.medphys.ucl.ac.uk/press/orbiter2006.pdf)

### Children of a Dead Earth

- Игра использует симуляцию n тел вместо патчед-коников; автор сознательно отказался от патчед-коников, сравнив их с собственным симулятором n тел и увидев сильное расхождение. [Fun with Orbital Mechanics (блог автора)](https://childrenofadeadearth.wordpress.com/2016/05/17/fun-with-orbital-mechanics/)
- Интегратор — симплектический четвёртого порядка, метод Фореста — Рута (Forest, Ruth, «Fourth-order symplectic integration», Physica D, 1990). [Fun with Orbital Mechanics](https://childrenofadeadearth.wordpress.com/2016/05/17/fun-with-orbital-mechanics/)
- Что даёт n тел: возмущения орбит (включая потерю периодичности), точки Лагранжа и орбиты вокруг них, а также тактику: возмущённую орбиту труднее перехватить, а орбитальная фазировка и перелёты Хохмана, разработанные для патчед-коников, работают хуже. [Fun with Orbital Mechanics](https://childrenofadeadearth.wordpress.com/2016/05/17/fun-with-orbital-mechanics/)
- Масштаб: Солнечная система смоделирована 1:1, с гиперболическими орбитами, точками Лагранжа и возмущениями; корабли могут держать станцию на орбите или уходить в свободное падение. [Steam: Children of a Dead Earth](https://store.steampowered.com/app/476530/Children_of_a_Dead_Earth/)
- Производительность: автор оценивает разумный размер флота в 5–10 капитальных кораблей и десятки–сотни ракет и дронов; основная работа ушла в оптимизацию n-тельного расчёта (кэширование, пространственное разбиение), а патчед-коники «намного быстрее». [Комментарии автора к Fun with Orbital Mechanics](https://childrenofadeadearth.wordpress.com/2016/05/17/fun-with-orbital-mechanics/)

### Nebulous: Fleet Command — полезный контрпример

- Корабли в Nebulous не движутся как настоящие космические аппараты: они ведут себя «скорее как подводные лодки или корабли», имеют максимальную скорость, а пространство «применяет трение» и останавливает корабль при потере мощности двигателей. [Официальная вики: Movement](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Movement)
- Тяга задаётся долями: 1/3, 2/3, Full, Flank; Flank даёт +50% к максимальной скорости, но каждый активный двигатель раз в секунду проверяется на повреждение. [Официальная вики: Movement](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Movement)

Вывод по разделу: реалистичная орбитальная механика встречается в трёх разных исполнениях — приближение с переключением SOI (KSP), численное интегрирование с отсечением слабых источников (Orbiter) и полное n-тело с симплектическим интегратором (Children of a Dead Earth). Nebulous сознательно отказывается от орбит в пользу тактического «морского» боя.

## 2. Ускорение времени и его совместимость с боем

### Kerbal Space Program: два режима с разной физикой

- Обычное ускорение («high-speed time warp») останавливает все физические расчёты, кроме гравитации и столкновений; доступно до 100 000× и запрещено, если корабль испытывает неорбитальное ускорение (в атмосфере, на поверхности, при включённой тяге). [KSP Wiki: Time warp](https://wiki.kerbalspaceprogram.com/wiki/Time_warp)
- Ступени ускорения: 1×, 5×, 10×, 50×, 100×, 1 000×, 10 000×, 100 000×; каждому телу соответствует своя система отсчёта, задающая минимальную высоту для каждой ступени. [KSP Wiki: Time warp](https://wiki.kerbalspaceprogram.com/wiki/Time_warp)
- Физическое ускорение (physics warp) считает физику для активного и ближних кораблей, но ограничено 1×, 2×, 3× и 4× из-за нагрузки на CPU; оно может приводить к неточностям и разрушению конструкции. [KSP Wiki: Time warp](https://wiki.kerbalspaceprogram.com/wiki/Time_warp)
- Понижение ступени при пересечении границы (например, вход в атмосферу) происходит не мгновенно: корабль какое-то время движется быстрее разрешённого, и последствия могут быть фатальными. [KSP Wiki: Time warp](https://wiki.kerbalspaceprogram.com/wiki/Time_warp)
- Документация kOS формулирует разницу точнее: в режиме «rails» многие расчёты не работают, корабль неуправляем, а положение объектов вычисляется только по кеплеровским элементам; в «physics»-режиме движок считает всю физику, но более грубым шагом. [kOS: WARP](https://ksp-kos.readthedocs.io/en/latest/structures/misc/timewarp.html)

### Children of a Dead Earth: время как ход, а не как множитель

- Бой идёт в реальном времени, а пауза и замедление боя в нём отсутствуют: на официальном форуме на вопрос «как поставить паузу и замедлить бой» дан ответ «нет, это сознательное решение, чтобы бой оставался напряжённым». [Официальный форум CoaDE: How to Pause in Combat?](https://childrenofadeadearth.boards.net/thread/109/)
- Долгие пустые участки боя сокращаются не множителем времени, а выходом из боя и ускорением до следующего «хода»: в официальной ветке сказано, что можно выйти из боя, где ничего не происходит, и ускорить время, пока цели не сблизятся, а затем начать новый ход. [Официальный форум CoaDE: Time acceleration when in combat would be nice](https://childrenofadeadearth.boards.net/thread/38/time-acceleration-when-combat-nice)
- Практическое следствие: бой с медленным сближением ракет может занимать десятки минут реального времени — в той же ветке описан перехват длиной 24 минуты. [Официальный форум CoaDE](https://childrenofadeadearth.boards.net/thread/38/time-acceleration-when-combat-nice)

### Nebulous: Fleet Command: реальное время с активной паузой

- В игре есть активная пауза; ускорение времени доступно консольной командой `time-scale INTEGER`, причём в вики сказано, что ускорять сверх 20 не рекомендуется, а активная пауза сбрасывает масштаб времени. [Официальная вики: Console Commands](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Console_Commands)
- Сенсоры в Nebulous работают циклами: захват и потеря треков раз в секунду, обновление треков раз в четверть секунды, причём циклы всех кораблей идут одновременно в одном кадре — это узкое место производительности. [Патчноут разработчика 0.1.0.8 (зеркало SteamDB)](https://steamdb.info/patchnotes/8358042/)
- Динамическое замедление кадра при перегрузке синхронизируется между игроками в мультиплеере. Источник вторичный (зеркало новостей), поэтому: **не подтверждено** по первоисточнику. [Зеркало новостей Nebulous](https://www.updatemonitor.com/app/887570/news)

### Сводка

| Проект | Механика времени | Что происходит с симуляцией |
| --- | --- | --- |
| KSP | Rails до 100 000×, physics 1–4× | В rails физика выключена, корабль неуправляем; в physics шаг грубеет |
| CoaDE | Ходы + реальное время без паузы | n-тело считается всегда, бой не замедляется |
| Nebulous | Реальное время, пауза, консольный `time-scale` | Все системы идут в одном кадре, перегрузка ведёт к замедлению |

## 3. Обнаружение и ракетный бой на больших дистанциях

### Children of a Dead Earth

- Сенсоры строятся как фотоприёмники с телескопом и близки к дифракционному пределу, потому что маломощны; размер пикселя считается по дифракции: при апертуре 10 см и длине волны 550 нм на 1000 км пиксель ≈ 7 м, на 100 км ≈ 70 см, на 10 км ≈ 7 см. [Sensors and Countermeasures (блог автора)](https://childrenofadeadearth.wordpress.com/2016/07/20/sensors-and-countermeasures/)
- Радиус разрешения определяет, где ракета отличит цель от ложной цели: чем лучше разрешение, тем дальше нужно запускать приманки. [Sensors and Countermeasures](https://childrenofadeadearth.wordpress.com/2016/07/20/sensors-and-countermeasures/)
- Основной метод наведения — инфракрасное самонаведение по факелу и радиаторам; ложные тепловые цели массивны и дороги, лазерное ослепление требует мощности, сравнимой с радиаторами, а залпы достигают сотен ракет. [Sensors and Countermeasures](https://childrenofadeadearth.wordpress.com/2016/07/20/sensors-and-countermeasures/)
- Когда противодействие подавляет всё, используется командное наведение с корабля; инерциальное наведение — крайний «глупый» вариант, уязвимый только к уклонению. [Sensors and Countermeasures](https://childrenofadeadearth.wordpress.com/2016/07/20/sensors-and-countermeasures/)
- Скрытность автор считает невыгодной: полный обзор неба занимает не более 4 часов, факел двигателя виден через всю Солнечную систему, радиаторы жизнеобеспечения — с десятков миллионов километров; игра исходит из того, что скрытность не является разумной тактикой. [Stealth in Space (блог автора)](https://childrenofadeadearth.wordpress.com/2016/07/12/stealth-in-space/)

### Nebulous: Fleet Command

- Радар видит не только по максимальной дальности: у сигнатур есть «радиус сигнатуры», вычисляемый из половины максимального размера коллайдера — от 39,5 м у «спринтера» до 138 м у «соломона»; любой модификатор, раздувающий сигнатуру, умножает и этот радиус (пример: рост сигнатуры на 1500% превращает 135 м в 2160 м). [Официальная вики: Radar](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Radar)
- Треки не равны целям: по треку накапливается разведданные (intel effort), и только по мере накопления раскрываются состояние корпуса, ПВО, ЦИК/оружие/двигатели; в визуальном диапазоне модель и загрузка корабля раскрываются полностью. [Официальная вики: Intelligence](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Intelligence)
- Маневрирование описывается приказами, а не траекториями: ORB (орбита вокруг точки), POS (занять позицию), HDG (держать курс), CRS (идти курсом), ROL, FRM (строй), ALD (стать ведущим). [Официальная вики: Ships](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Ships)
- Реклама игры прямо заявляет ставку на «реалистичные радары, средства РЭБ, сложные манёвры в 3D-пространстве и точное наведение на цель». [Steam: NEBULOUS: Fleet Command](https://store.steampowered.com/app/887570/NEBULOUS_Fleet_Command/)

### Attack Vector: Tactical

- Правила делят оружие на два класса: лучевое и самонаводящееся; во введении это объясняется аналогией «у полицейского есть пистолет и собака» — пуля не догоняется, а собака медленнее, но может менять курс. [AV:T Tutorial (PDF, официальный сайт)](https://www.adastragames.com/s/AVT_Tutorial.pdf)
- В оглавлении туториала электроника вынесена в отдельный блок: (D6.0) Electronics systems, с. 98, включая (D6.1) Electronic Warfare, (D6.2) Sensors, (D6.3) High Resolution Targeting System (HIRTS). [AV:T Tutorial (PDF)](https://www.adastragames.com/s/AVT_Tutorial.pdf)
- Точные дальности обнаружения, расход delta-v ракет и правила сенсоров: **не подтверждено** — полный рулбук платный, а в открытом туториале видна только структура разделов. [Страница продукта AV:T](https://www.adastragames.com/products/p/attack-vectortactical-second-edition-rulebook)

### Objects in Space

- Бой построен по модели «холодной войны на подводных лодках», а не «собачьих схваток»: игрок идёт в тишине, планирует манёвры заранее и в случае угрозы уходит в полное затемнение, надеясь не появиться на чужих сканерах. [Steam: Objects in Space](https://store.steampowered.com/app/824070/Objects_in_Space/)
- Игра 2D, с упором на скрытность и планирование, а не на визуальный контакт; это ближайший по духу пример «войны сенсоров» в 2D. [Steam: Objects in Space](https://store.steampowered.com/app/824070/Objects_in_Space/)

### ΔV: Rings of Saturn

- Игра определяется разработчиком как «hard sci-fi, top-down physics based space mining simulator»: 2D-вид сверху, физика реального полёта, но масштаб — кольца Сатурна, а не межпланетные дистанции. [Пресс-кит Kodera Software](https://games.kodera.pl/dv-presskit/)
- Изменение темпа времени одно время влияло на урон: при замедлении «адреналиновой реакцией» одни повреждения становились слабее, другие сильнее, поэтому в 1.0.33 урон сделали независимым от темпа времени. [Патчноут 1.0.33 «Matter of Time»](https://steamcommunity.com/games/846030/announcements/detail/3686807969104690728)

### Сводка

Три разных ответа на «большие дистанции»: физика сенсоров и тепла (CoaDE), радиолокационная война с треками и РЭБ (Nebulous), а также концептуальная модель «подводной лодки в космосе» (Objects in Space). Attack Vector: Tactical даёт настольную формализацию тех же вопросов, но его детали закрыты платным рулбуком.

## 4. Интерфейс планирования манёвров и подсказки борткомпьютера

### Kerbal Space Program: узел манёвра

- Узел манёвра — запланированное изменение скорости по орбите; несколько узлов влияют друг на друга, а на навбале показывается только ближайший. [KSP Wiki: Maneuver node](https://wiki.kerbalspaceprogram.com/wiki/Maneuver_node)
- Управление по осям: prograde/retrograde (скорость), normal/anti-normal (наклонение), radial-in/radial-out (поворот орбиты). [KSP Wiki: Maneuver node](https://wiki.kerbalspaceprogram.com/wiki/Maneuver_node)
- Интерфейс показывает три числа: требуемое изменение скорости в м/с, расчётное время горения и время до узла. [KSP Wiki: Maneuver node](https://wiki.kerbalspaceprogram.com/wiki/Maneuver_node)
- Ключевое упрощение: узел предполагает мгновенное изменение скорости, поэтому идеальное исполнение невозможно, и рекомендуется делить горение пополам до и после узла. [KSP Wiki: Maneuver node](https://wiki.kerbalspaceprogram.com/wiki/Maneuver_node)
- В карьере узлы недоступны до улучшения станции слежения и центра управления; кнопки «+»/«−» переносят манёвр на следующий/предыдущий виток. [KSP Wiki: Maneuver node](https://wiki.kerbalspaceprogram.com/wiki/Maneuver_node)

### kOS: тот же узел, но из программы

- kOS даёт структуру `ManeuverNode` с конструктором `NODE(time, radial, normal, prograde)`, операциями `ADD`/`REMOVE` и полями `DELTAV`, `PROGRADE`, `RADIALOUT`, `NORMAL` и т. д. [kOS: Maneuver Node](https://ksp-kos.readthedocs.io/en/latest/structures/vessels/node.html)
- Ограничение движка: узлы манёвра существуют только у активного корабля игрока, поэтому скрипт на другом корабле не сможет ими пользоваться. [kOS: Maneuver Node](https://ksp-kos.readthedocs.io/en/latest/structures/vessels/node.html)
- kOS не исполняет узлы сам: «вы всё ещё должны написать код, решающий, как успешно выполнить запланированный манёвр». [kOS: Maneuver Node](https://ksp-kos.readthedocs.io/en/latest/structures/vessels/node.html)

### MechJeb: автопилот-планировщик

- Планировщик манёвров MechJeb умеет: межпланетный перелёт с ограничением по времени или по графику «свиная отбивная» (porkchop plot) с кнопкой «Lowest dV», би-импульсный перелёт к цели внутри одной SOI, изменение апосидов/наклонения/долготы узла, крукуляризацию, сближение (совмещение плоскостей → перелёт Хохмана → выравнивание скоростей) и резонансные орбиты для развёртывания группировок. [MechJeb2 Wiki: Maneuver Planner](https://github.com/MuMech/MechJeb2/wiki/Maneuver-Planner)
- Это работающий пример «борткомпьютера, который предлагает траекторию»: игрок выбирает критерий (время, минимальная delta-v, конкретный виток), а не считает интеграл вручную. [MechJeb2 Wiki: Maneuver Planner](https://github.com/MuMech/MechJeb2/wiki/Maneuver-Planner)

### Orbiter: набор MFD-планировщиков

- Режим Sync orbit MFD показывает относительное наклонение (RInc) и списки времени до опорной точки для корабля и цели (Sh-ToR, Tg-ToR), отмечая лучшую пару таймингов. [Руководство Orbiter (PDF, Wayback)](https://web.archive.org/web/20070806140823/http://orbit.medphys.ucl.ac.uk/download/Orbiter.pdf)
- Режим Transfer MFD считает орбиты перехода между планетами и лунами, а штатный комплект дополнен плагином TransX, который «заменяет и расширяет» Transfer. [Руководство Orbiter (PDF, Wayback)](https://web.archive.org/web/20070806140823/http://orbit.medphys.ucl.ac.uk/download/Orbiter.pdf)

### Nebulous: Fleet Command

- Интерфейс строится вокруг приказов движения (ORB/POS/HDG/CRS) и ручного выставления курса; отдельного планировщика траекторий в официальной вики не описано, а игроки на форумах обсуждают, что «виджета» для этого не хватает. [Официальная вики: Ships](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Ships)
- Это осознанный контраст: в реальном времени с паузой интерфейс строится вокруг приказов, а не вокруг расчёта будущей орбиты. [Официальная вики: Console Commands](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Console_Commands)

### Children of a Dead Earth

- Планирование перехватов делается через смену системы отсчёта: игрок переключает её на флот противника или станцию и подгоняет узлы манёвра флота, чтобы получить нужный перехват. Источник — обсуждение игроков, поэтому: **не подтверждено** первоисточником. [Steam-обсуждение CoaDE: Relative frame of reference](https://steamcommunity.com/app/476530/discussions/0/2937993847767804759/)

## 5. Скриптовые API и моды

### kOS для KSP

- kOS — мод, дающий бортовой компьютер с собственным языком (KerboScript): в документации есть управление полётом (cooked и raw), предсказание траектории, информация о деталях, файловый ввод-вывод, терминал и GUI, связь, перенос ресурсов, тома и файлы, telnet-сервер и машинный код. [kOS: Documentation TOC](https://ksp-kos.readthedocs.io/en/latest/contents.html)
- Управление временем доступно скриптам: `kuniverse:timewarp` с режимами RAILS/PHYSICS, таблицами допустимых множителей, методами `WARPTO` и `CANCELWARP` и признаком `ISSETTLED`; kOS сам выбирает ближайший допустимый множитель, если запросить недопустимый. [kOS: WARP](https://ksp-kos.readthedocs.io/en/latest/structures/misc/timewarp.html)
- Скрипты могут создавать и удалять узлы манёвра, но не исполнять их автоматически и не управлять узлами чужих кораблей. [kOS: Maneuver Node](https://ksp-kos.readthedocs.io/en/latest/structures/vessels/node.html)
- kOS расширяется аддонами под конкретные моды (Action Groups Extended, RemoteTech, Kerbal Alarm Clock, Infernal Robotics, DMagic Orbital Science, Trajectories), то есть предоставляет стабильный слой поверх API модов. [kOS: Addons](https://ksp-kos.readthedocs.io/en/latest/addons.html)
- Сам MechJeb — открытый C#-мод (GPLv3), который строит поверх API KSP автопилоты и планировщики; это доказательство, что API KSP достаточно для полноценного автопилота. [MechJeb2 README](https://github.com/MuMech/MechJeb2)

### NEBULOUS: Fleet Command

- Официальное руководство по моддингу описывает полный цикл: настроить окружение, получить доступ к коду игры, собрать свои компоненты, написать код, скомпилировать и загрузить в Workshop; моддинг идёт через сборки C#/Unity. [Официальная вики: Modding/Guides](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Modding/Guides)
- Официальный гайд «The Basics of Modding NEBULOUS» опубликован в Steam Workshop и описывает компоненты, сокеты, стоимость и привязки (Bind To Tag, Rotate To Fit). [Steam-руководство: The Basics of Modding NEBULOUS](https://steamcommunity.com/sharedfiles/filedetails/?id=2633083900)
- Кампания 2026 года добавляет редактор кампаний с менеджером скриптов: сценарии, подкрепления, изменение поведения ИИ. Источник — пресс-релиз издателя, поэтому детали API: **не подтверждено**. [Пресс-релиз Hooded Horse](https://www.gamespress.com/es/NEBULOUS-Fleet-Command-campaign-update)

### Children of a Dead Earth

- Движок поддерживает моды «чёрным ящиком» для неиспытанных и фантастических технологий, а все игровые данные — от уровней до свойств материалов — доступны моддерам; поддерживается Steam Workshop и экспорт проектов прямо из игры. [Steam: Children of a Dead Earth](https://store.steampowered.com/app/476530/Children_of_a_Dead_Earth/)

### Juno: New Origins (Vizzy)

- Vizzy — визуальное программирование полёта: инструкции с квадратными углами, выражения с возвратом значения, события (например, On Start), переменные, пользовательские инструкции и выражения. [Официальный блог Jundroo: Vizzy](https://www.simplerockets.com/Blog/View/120034/Vizzy)
- Исполнение жёстко ограничено: потоки не фоновые, а чередуются в главном потоке игры, и программа выполняет не более 25 инструкций за кадр (лимит настраивается в XML-модификаторе `maxInstructionsPerFrame`). [Официальный блог Jundroo: Vizzy](https://www.simplerockets.com/Blog/View/120034/Vizzy)

## 6. Открытые движки и библиотеки

### GMAT (General Mission Analysis Tool)

- Открытый инструмент проектирования и навигации космических миссий, разрабатываемый NASA совместно с промышленностью и сообществом; текущая версия R2026a. [SourceForge: GMAT](https://sourceforge.net/projects/gmat/)
- Лицензия, указанная на странице проекта, — Apache License 2.0 (исторически проект распространялся под NASA Open Source Agreement 1.3, что видно по документации R2012a). [SourceForge: GMAT](https://sourceforge.net/projects/gmat/) и [NOSA 1.3 в исходниках GMAT R2012a](http://svn.code.sf.net/p/gmat/code/tags/R2012a%20Beta/doc/help/src/NOSA.xml)
- Возможности: высокоточное проектирование миссий, оптимизация манёвров и траекторий, определение орбит (batch и EKFS) с симуляцией измерений, импульсная delta-v и непрерывная тяга (низкая, средняя, высокая). [SourceForge: GMAT](https://sourceforge.net/projects/gmat/)
- Для игры это тяжёлый настольный инструмент с собственным скриптовым языком и интерфейсом на wxWidgets, а не библиотека для встраивания. [SourceForge: GMAT](https://sourceforge.net/projects/gmat/)

### Orekit

- Низкоуровневая библиотека динамики космического полёта на Java: орбиты, даты, ориентация, системы координат, преобразования, propagators, наведение; развивается с 2002 года, открыта с 2008-го. [Orekit: About](https://www.orekit.org/)
- Лицензия Apache 2.0, «без условий для пользовательского кода»; есть Python-обёртка. [Orekit: About](https://www.orekit.org/)
- Промышленное применение: Airbus (Quartz FDS), Thales Alenia Space (SpaceBus Neo), CNES/ESA (мониторинг сближения ATV с МКС), NRL, SSC. [Orekit: About](https://www.orekit.org/)

### poliastro

- Астодинамика на Python; репозиторий заархивирован (`archived: true`), лицензия MIT, последний push — 14.10.2023, 142 открытых issue. [GitHub API: poliastro](https://api.github.com/repos/poliastro/poliastro)
- Вывод: как зависимость для игры не подходит — проект остановлен. [GitHub: poliastro](https://github.com/poliastro/poliastro)

### Пригодность для игры

- Ни GMAT, ни Orekit, ни poliastro не являются игровыми движками: это библиотеки и настольные инструменты без рендера, ввода и игрового цикла. [Orekit: About](https://www.orekit.org/), [SourceForge: GMAT](https://sourceforge.net/projects/gmat/)
- Orekit ближе всего к «движку орбит»: Java + Python-обёртка, Apache 2.0, промышленное применение. [Orekit: About](https://www.orekit.org/)
- poliastro закрыт, поэтому любые планы на него нужно считать рискованными. [GitHub API: poliastro](https://api.github.com/repos/poliastro/poliastro)

## Что взять для KosmoBoy

1. **Собственный интегратор, а не патчед-коники.** CoaDE получил возмущения и точки Лагранжа только после отказа от патчед-коников, а KSP прямо ограничен сферами влияния. [Fun with Orbital Mechanics](https://childrenofadeadearth.wordpress.com/2016/05/17/fun-with-orbital-mechanics/), [KSP Wiki: Sphere of influence](https://wiki.kerbalspaceprogram.com/wiki/Sphere_of_influence)
2. **Порог отсечения гравитационных источников вместо жёстких SOI.** Orbiter суммирует потенциалы тел, у которых вклад выше порога `U_0`, — это дешевле полного n-тела и не даёт скачков на границе. [Orbiter 2006 paper](http://orbit.medphys.ucl.ac.uk/press/orbiter2006.pdf)
3. **Симплектический интегратор фиксированного порядка как база.** Автор CoaDE выбрал метод Фореста — Рута четвёртого порядка и отдельно отмечал, что основная работа — оптимизация n-тела. [Fun with Orbital Mechanics](https://childrenofadeadearth.wordpress.com/2016/05/17/fun-with-orbital-mechanics/)
4. **Разделить «рельсы» и «физику», как KSP, но с явным контрактом.** В KSP rails-режим отключает физику и управление, а physics-режим ограничен 4×; для KosmoBoy это означает два разных класса симуляции с разными гарантиями точности. [KSP Wiki: Time warp](https://wiki.kerbalspaceprogram.com/wiki/Time_warp), [kOS: WARP](https://ksp-kos.readthedocs.io/en/latest/structures/misc/timewarp.html)
5. **Не повторять ошибку перехода между системами отсчёта.** Разработчик KSP признал, что расхождение орбиты после смены SOI вызвано кодом смены системы отсчёта, а не точностью оценки. [Devnote: Smooth Transitions](https://kerbaldevteam.tumblr.com/post/114526520371/devnote-tuesday-smooth-transitions)
6. **Бой должен уметь замедляться, иначе получится CoaDE.** В CoaDE пауза и замедление сознательно запрещены, из-за чего перехват может длиться 24 минуты; для KosmoBoy с межпланетным масштабом нужен управляемый темп времени и в бою тоже. [Форум CoaDE: How to Pause in Combat?](https://childrenofadeadearth.boards.net/thread/109/)
7. **Сенсоры как отдельная подсистема с накоплением трека, а не как «радиус видимости».** Nebulous разделяет захват трека и разведданные по нему, а CoaDE считает разрешение через дифракцию; это готовые модели для 2D-игры. [Вики Nebulous: Intelligence](https://wiki.hoodedhorse.com/NEBULOUS_Fleet_Command/index.php?title=Intelligence), [CoaDE: Sensors and Countermeasures](https://childrenofadeadearth.wordpress.com/2016/07/20/sensors-and-countermeasures/)
8. **Ракеты двух классов с разными профилями — как «пистолет и собака» в AV:T.** Лучевое оружие не догоняется, самонаводящееся меняет курс; в KosmoBoy это естественно ложится на дальние ракеты с маневром сближения и ближние с конечным участком. [AV:T Tutorial (PDF)](https://www.adastragames.com/s/AVT_Tutorial.pdf)
9. **Планировщик должен предлагать варианты, а не один ответ.** MechJeb даёт porkchop-график, режимы «минимальная delta-v» и «заданное время»; для KosmoBoy это прообраз компромисса «скорость сближения против остатка топлива». [MechJeb2: Maneuver Planner](https://github.com/MuMech/MechJeb2/wiki/Maneuver-Planner)
10. **Скриптовому API нужен бюджет исполнения на тик и запрет фоновых потоков.** Vizzy выполняет не более 25 инструкций за кадр в главном потоке игры — простая и проверенная защита от скриптов, вешающих симуляцию. [Jundroo: Vizzy](https://www.simplerockets.com/Blog/View/120034/Vizzy)
