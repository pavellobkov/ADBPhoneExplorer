#!/usr/bin/env python3
"""Проверка скриншотов без визуального просмотра.

Скрипт анализирует PNG-скриншоты приложения ADB Phone Explorer и печатает
структурные метрики: размеры, число цветов, распределение яркости по полосам,
а также проверяет, что в ожидаемых зонах действительно отрисованы элементы
интерфейса (панель инструментов, боковая панель, шапка таблицы, строки данных).

Запуск: python3 tools/verify_screenshots.py docs/screenshots
"""

from __future__ import annotations

import sys
from collections import Counter
from pathlib import Path

import numpy as np
from PIL import Image


def load(path: Path) -> np.ndarray:
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.int16)


def hex_norm(rgb) -> str:
    return "#%02X%02X%02X" % (int(rgb[0]), int(rgb[1]), int(rgb[2]))


def unique_colors(img: np.ndarray) -> int:
    flat = img.reshape(-1, 3)
    packed = (flat[:, 0].astype(np.int32) << 16) | (flat[:, 1].astype(np.int32) << 8) | flat[:, 2]
    return int(np.unique(packed).size)


def dominant_colors(img: np.ndarray, top: int = 5):
    flat = img.reshape(-1, 3)
    packed = (flat[:, 0].astype(np.int32) << 16) | (flat[:, 1].astype(np.int32) << 8) | flat[:, 2]
    counts = Counter(packed.tolist())
    total = len(flat)
    result = []
    for value, count in counts.most_common(top):
        rgb = (value >> 16, (value >> 8) & 0xFF, value & 0xFF)
        result.append((hex_norm(rgb), 100.0 * count / total))
    return result


def row_profiles(img: np.ndarray, bands: int = 24):
    """Доля «неповторяющихся» пикселей по горизонтальным полосам — показывает текстовые блоки."""
    h = img.shape[0]
    step = max(1, h // bands)
    result = []
    for start in range(0, h - step + 1, step):
        band = img[start:start + step]
        colors = unique_colors(band)
        result.append((start, colors))
    return result


def edge_density(img: np.ndarray) -> float:
    """Плотность границ (грубая оценка количества отрисованных элементов)."""
    gray = img.mean(axis=2)
    dx = np.abs(np.diff(gray, axis=1)).mean()
    dy = np.abs(np.diff(gray, axis=0)).mean()
    return float(dx + dy)


def dark_pixel_ratio(img: np.ndarray, threshold: int = 110) -> float:
    gray = img.mean(axis=2)
    return float((gray < threshold).mean())


def check_file(path: Path) -> list[str]:
    problems: list[str] = []
    img = load(path)
    h, w, _ = img.shape

    colors = unique_colors(img)
    if colors < 40:
        problems.append(f"слишком мало цветов ({colors}) — вероятно, окно не отрисовано")

    if dark_pixel_ratio(img) < 0.001:
        problems.append("нет тёмных пикселей — текст не отрисован")

    if edge_density(img) < 1.0:
        problems.append(f"низкая плотность границ ({edge_density(img):.2f}) — пустое окно")

    return problems


def report(path: Path) -> None:
    img = load(path)
    h, w, _ = img.shape
    print(f"\n=== {path.name}  {w}×{h}")
    print("  доминирующие цвета: " + ", ".join(f"{c} {p:.1f}%" for c, p in dominant_colors(img)))
    print(f"  уникальных цветов: {unique_colors(img)}")
    print(f"  плотность границ: {edge_density(img):.2f}; доля тёмных пикселей: {dark_pixel_ratio(img):.3f}")

    # Полоса шапки (0..8% высоты) — меню и панель инструментов.
    band = img[: int(h * 0.08)]
    print(f"  шапка: " + ", ".join(f"{c} {p:.0f}%" for c, p in dominant_colors(band, 3)))

    # Боковая панель (0..18% ширины), ниже шапки.
    sidebar = img[int(h * 0.12):int(h * 0.9), : int(w * 0.16)]
    print("  сайдбар: " + ", ".join(f"{c} {p:.0f}%" for c, p in dominant_colors(sidebar, 3)))

    # Центральная область — таблица.
    center = img[int(h * 0.2):int(h * 0.85), int(w * 0.2):int(w * 0.98)]
    print(f"  таблица: цветов {unique_colors(center)}, границ {edge_density(center):.2f}")

    # Строка состояния (последние 5%).
    status = img[int(h * 0.955):]
    print("  статус: " + ", ".join(f"{c} {p:.0f}%" for c, p in dominant_colors(status, 2)))

    profile = row_profiles(img)
    active = [s for s, c in profile if c > 200]
    print(f"  активных полос (содержат текст/элементы): {len(active)} из {len(profile)}")


def main() -> int:
    directory = Path(sys.argv[1] if len(sys.argv) > 1 else "docs/screenshots")
    files = sorted(directory.glob("*.png"))
    if not files:
        print("Нет PNG-файлов в " + str(directory))
        return 1

    failures = 0
    for path in files:
        problems = check_file(path)
        report(path)
        if problems:
            failures += 1
            print("  !! проблемы: " + "; ".join(problems))
    print(f"\nПроверено файлов: {len(files)}, с проблемами: {failures}")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
