"""Writes the sample workbooks of the Excel AI page (public/samples/excel).

All figures are invented and the buyers and suppliers do not exist. The seed is
fixed, so running this again gives the same figures. Needs openpyxl:

    python scripts/make-excel-samples.py
"""

import random
from datetime import date, datetime, timedelta
from pathlib import Path

from openpyxl import Workbook
from openpyxl.styles import Font, PatternFill
from openpyxl.utils import get_column_letter

OUT = Path(__file__).resolve().parent.parent / "public" / "samples" / "excel"
RNG = random.Random(2026)


def save(name, sheets):
    book = Workbook()
    book.remove(book.active)
    book.properties.creator = "BunonBrain sample data"
    book.properties.created = book.properties.modified = datetime(2026, 12, 26)
    for title, header, rows in sheets:
        ws = book.create_sheet(title)
        ws.append(header)
        for row in rows:
            ws.append(row)
        for cell in ws[1]:
            cell.font = Font(bold=True)
            cell.fill = PatternFill("solid", fgColor="E7EDB0")
        for i, column in enumerate(ws.iter_cols(), 1):
            ws.column_dimensions[get_column_letter(i)].width = max(len(str(c.value)) for c in column[:1]) + 6
            for cell in column[1:]:
                if isinstance(cell.value, date):
                    cell.number_format = "yyyy-mm-dd"
        ws.freeze_panes = "A2"
    book.save(OUT / name)
    print(name, [(t, len(r)) for t, _, r in sheets])


def order_book():
    styles = [("Crew neck T-shirt", 7.5, 3.1), ("Polo shirt", 13.2, 5.4), ("Fleece hoodie", 24.0, 9.8), ("Woven shirt", 21.5, 7.9), ("Jogger pant", 17.0, 6.6)]
    buyers = ["Nordfell", "Harbour & Pine", "Casa Lume", "Bluewren"]
    rows = []
    for i in range(24):
        style, smv, price = styles[i % len(styles)]
        rows.append([
            f"SMP-{1001 + i}", buyers[(i * 3 + i // 5) % len(buyers)], style, RNG.choice(["Black", "Navy", "White", "Olive"]),
            RNG.randrange(20, 160) * 100, smv, date(2026, 12, 30) + timedelta(days=i * 2 + RNG.randrange(0, 5)), price,
        ])
    save("sample-order-book.xlsx", [("Orders", ["PO No", "Buyer", "Style", "Color", "Order Qty", "SMV", "Ex-Factory Date", "FOB Price"], rows)])


def line_output():
    # Line 4 falls behind and Line 2 has the most defects, so there is something to find.
    share = {"Line 1": 0.97, "Line 2": 0.93, "Line 3": 1.01, "Line 4": 0.71, "Line 5": 0.95, "Line 6": 0.90}
    defect = {"Line 1": 0.031, "Line 2": 0.092, "Line 3": 0.026, "Line 4": 0.047, "Line 5": 0.034, "Line 6": 0.041}
    target = {"Line 1": 1200, "Line 2": 950, "Line 3": 1200, "Line 4": 800, "Line 5": 1050, "Line 6": 700}
    rows, day = [], date(2026, 12, 14)
    while day <= date(2026, 12, 24):
        if day.weekday() != 4:  # Friday is the weekly holiday.
            for line, goal in target.items():
                made = round(goal * share[line] * RNG.uniform(0.95, 1.05))
                checked = round(made * RNG.uniform(0.28, 0.32))
                rows.append([day, line, 28 if goal > 1000 else 24, goal, made, checked, round(checked * defect[line] * RNG.uniform(0.8, 1.2))])
        day += timedelta(days=1)
    save("sample-line-output.xlsx", [("Output", ["Date", "Line", "Operators", "Target", "Output", "Checked Qty", "Defects"], rows)])


def supplier_check():
    items = [("Single jersey fabric", "kg"), ("Fleece fabric", "kg"), ("Rib fabric", "kg"), ("Main label", "pcs"), ("Care label", "pcs"), ("Zipper 20 cm", "pcs"),
             ("Shirt button", "pcs"), ("Sewing thread", "cone"), ("Poly bag", "pcs"), ("Carton", "pcs"), ("Drawstring", "pcs"), ("Hang tag", "pcs")]
    supplier, received = [], []
    for i, (item, unit) in enumerate(items):
        po = f"SPO-{501 + i}"
        qty = RNG.randrange(8, 60) * (100 if unit != "pcs" else 1000)
        name = ["Meghna Textile Mill (sample)", "Delta Trims (sample)", "Padma Packaging (sample)"][0 if unit == "kg" else 1 if i < 8 or i > 9 else 2]
        if i != 10:  # SPO-511 reached the store but is missing from the supplier's list.
            supplier.append([po, name, item, qty, unit])
        if i != 6:  # SPO-507 is on the supplier's list but was never received.
            short = {1: 0.92, 4: 0.85, 8: 1.05}.get(i, 1)  # Two deliveries were short and one was over.
            received.append([po, name, item, round(qty * short), unit])
    header = ["PO No", "Supplier", "Item", "Quantity", "Unit"]
    save("sample-supplier-delivery.xlsx", [("Supplier list", header, supplier)])
    save("sample-goods-received.xlsx", [("Goods received", header, received)])


OUT.mkdir(parents=True, exist_ok=True)
order_book()
line_output()
supplier_check()
