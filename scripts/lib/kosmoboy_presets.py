"""Библиотека пресетов манёвров KosmoBoy (тикет 88, правила тикета 09 § 11).

Пресеты — обычные функции поверх командного слоя: они читают картину мира из ctx
и подают приказы через ctx.orders — тот же слой, что у интерфейса и прогноза.
Кнопки интерфейса (вторая версия) будут звать эти же функции, поэтому манёвр из кнопки
и манёвр из программы не могут разойтись.

Пресеты не помнят ничего между вызовами и не лезут в мир сами: только чтение картины
и приказ. Всё, что можно выразить прямым приказом, выражается им — пресет лишь считает
числа. Доступно сейчас: burn_dv, circularize, hold. Требующие решения Ламберта
(intercept, close, launch_plan) появятся вместе с наведением (тикет 23).
"""

import math

# Гравитационная постоянная, м³/(кг·с²) — та же, что в PhysicsConstants ядра.
_GRAVITATIONAL_CONSTANT = 6.6743e-11

# Ниже такого импульса прожиг не нужен: это в разы меньше минимального импульса шага.
_MIN_DV_M_S = 0.1


def burn_dv(ctx, delta_v_m_s, direction_rad=None, preset=None, at=None, throttle=None):
    """Прожиг на заданную Δv, м/с.

    Транслирует в ctx.orders.burn только заданные аргументы — приказ из пресета
    неотличим от прямого приказа той же строки (одинаковые хеши прогона).
    """
    if delta_v_m_s is None:
        raise TypeError("burn_dv требует delta_v_m_s")
    kwargs = {"delta_v_m_s": delta_v_m_s}
    if direction_rad is not None:
        kwargs["direction_rad"] = direction_rad
    if preset is not None:
        kwargs["preset"] = preset
    if throttle is not None:
        kwargs["throttle"] = throttle
    if at is not None:
        kwargs["at"] = at
    ctx.orders.burn(**kwargs)


def circularize(ctx, at=None):
    """Вив-вива до круговой орбиты в текущей точке относительно доминирующего тела.

    Считает точный импульс по картине: v_круг = sqrt(μ/r), направление касательной —
    перпендикуляр радиуса в сторону движения; Δv = v_круг·ê_t − v. Почти круговую орбиту
    (|Δv| < 0,1 м/с) не трогает и пишет об этом в журнал.
    """
    nav = ctx.nav
    if not nav or not nav.get("orbit"):
        ctx.log("circularize: орбиты относительно тела нет — пресет не применим.")
        return

    body_id = nav.get("dominant_body_id")
    body = next((item for item in ctx.bodies if item["id"] == body_id), None)
    if body is None:
        ctx.log("circularize: доминирующее тело не найдено в картине — пресет не применим.")
        return

    state = nav["relative_state"]
    rx, ry = state["position_m"]["x"], state["position_m"]["y"]
    vx, vy = state["velocity_m_s"]["x"], state["velocity_m_s"]["y"]
    radius = math.hypot(rx, ry)
    if radius <= 0:
        ctx.log("circularize: нулевой радиус-вектор — пресет не применим.")
        return

    mu = _GRAVITATIONAL_CONSTANT * body["mass_kg"]
    circular_speed = math.sqrt(mu / radius)
    # Касательный орт: на 90° от радиуса в сторону вращения (знак по векторному произведению).
    if rx * vy - ry * vx >= 0:
        tx, ty = -ry / radius, rx / radius
    else:
        tx, ty = ry / radius, -rx / radius
    dvx, dvy = circular_speed * tx - vx, circular_speed * ty - vy
    delta_v = math.hypot(dvx, dvy)

    if delta_v < _MIN_DV_M_S:
        ctx.log(
            "circularize: орбита уже почти круговая (Δv = "
            f"{delta_v:.3f} м/с) — прожиг не нужен."
        )
        return

    ctx.orders.burn(delta_v_m_s=delta_v, direction_rad=math.atan2(dvy, dvx), at=at)
    ctx.log(f"circularize: подан прожиг на {delta_v:.1f} м/с до круговой орбиты.")


def hold(ctx, at=None):
    """Держать текущую ориентацию корпуса: доворот к углу на момент приказа."""
    ship = ctx.ship
    if not ship or "angle_rad" not in ship:
        ctx.log("hold: корабля в картине нет — пресет не применим.")
        return
    ctx.orders.attitude(direction_rad=ship["angle_rad"], at=at)
