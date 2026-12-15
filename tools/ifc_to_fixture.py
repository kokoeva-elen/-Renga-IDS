"""Экспорт IFC-файла в JSON-фикстуру для тестов RengaIdsChecker.Core (CheckModel с фактическими типами IFC).
Использование: python -I ifc_to_fixture.py <in.ifc> <out.json> [--products-only]   |   python -I ifc_to_fixture.py --dir <TestCases> <outDir>
Требуется: pip install ifcopenshell
Значения переводятся в SI так же, как в IfcOpenShell ifctester (ifcopenshell.util.unit)."""
import sys, os, json, glob
import ifcopenshell, ifcopenshell.util.element as ue, ifcopenshell.util.unit as uu

def conv(prop, raw, ifc):
    try:
        unit = uu.get_property_unit(prop, ifc)
    except Exception:
        unit = None
    if unit is not None and getattr(unit, "Name", None) and isinstance(raw, (int, float)) and not isinstance(raw, bool):
        try:
            out_prefix = "KILO" if unit.UnitType == "MASSUNIT" else None
            return uu.convert(raw, getattr(unit, "Prefix", None), unit.Name, out_prefix, uu.si_type_names[unit.UnitType])
        except Exception:
            return raw
    return raw

def val(v):
    """Python-значение → {"kind","value"}."""
    if v is None: return None
    if isinstance(v, bool): return {"kind": "Boolean", "value": v}
    if isinstance(v, int): return {"kind": "Integer", "value": v}
    if isinstance(v, float): return {"kind": "Real", "value": v}
    if isinstance(v, str):
        if v == "UNKNOWN": return {"kind": "Logical", "value": None, "maybeString": True}
        return {"kind": "String", "value": v}
    return {"kind": "Reference"}

def wrapped(x, prop, ifc):
    if x is None: return None
    raw = x.wrappedValue if hasattr(x, "wrappedValue") else x
    out = val(conv(prop, raw, ifc) if isinstance(raw, (int, float)) and not isinstance(raw, bool) else raw)
    if out and out.get("maybeString") and x.is_a("IfcLogical"):
        out = {"kind": "Logical", "value": None}
    elif out and out.get("maybeString"):
        out = {"kind": "String", "value": "UNKNOWN"}
    if x.is_a("IfcLogical") and isinstance(raw, bool): out = {"kind": "Logical", "value": raw}
    if x.is_a() in ("IfcInteger", "IfcPositiveInteger", "IfcCountMeasure") and isinstance(raw, float) and raw.is_integer():
        out = {"kind": "Integer", "value": int(raw)}
    return out

def prop_data(p, ifc, from_type):
    d = {"name": p.Name, "fromType": from_type, "values": [], "ifcType": None, "state": "Empty"}
    if p.is_a("IfcPropertySingleValue"):
        if p.NominalValue is not None:
            d["ifcType"] = p.NominalValue.is_a().upper(); v = wrapped(p.NominalValue, p, ifc)
            if v: d["values"].append(v)
    elif p.is_a("IfcPropertyEnumeratedValue"):
        vs = p.EnumerationValues or []
        if vs: d["ifcType"] = vs[0].is_a().upper(); d["values"] = [w for w in (wrapped(x, p, ifc) for x in vs) if w]
    elif p.is_a("IfcPropertyListValue"):
        vs = p.ListValues or []
        if vs: d["ifcType"] = vs[0].is_a().upper(); d["values"] = [w for w in (wrapped(x, p, ifc) for x in vs) if w]
    elif p.is_a("IfcPropertyBoundedValue"):
        vs = [x for x in (p.UpperBoundValue, p.LowerBoundValue, p.SetPointValue) if x is not None]
        if vs: d["ifcType"] = vs[0].is_a().upper(); d["values"] = [w for w in (wrapped(x, p, ifc) for x in vs) if w]
    elif p.is_a("IfcPropertyTableValue"):
        try:
            units = uu.get_property_table_unit(p, ifc)
        except Exception:
            units = {}
        pairs = []
        for col in ("Defining", "Defined"):
            unit = (units or {}).get(col + "Unit")
            for x in (getattr(p, col + "Values") or []):
                raw = x.wrappedValue
                if unit is not None and getattr(unit, "Name", None) and isinstance(raw, (int, float)) and not isinstance(raw, bool):
                    try:
                        raw = uu.convert(raw, getattr(unit, "Prefix", None), unit.Name, None, uu.si_type_names[unit.UnitType])
                    except Exception:
                        pass
                pairs.append((val(raw), x.is_a().upper()))
        if pairs:
            d["ifcType"] = pairs[0][1]
            d["values"] = [w for w, _ in pairs if w]; d["valueTypes"] = [t for w, t in pairs if w]
    elif p.is_a("IfcPhysicalSimpleQuantity"):
        decl = p.declaration.as_entity().attribute_by_index(3).type_of_attribute().declared_type().name()
        d["ifcType"] = decl.upper()
        raw = p[3]
        if raw is not None: d["values"].append(val(conv(p, raw, ifc)))
    else:
        d["state"] = "NotReadable"; d["note"] = p.is_a()
        return d
    d["values"] = [v for v in d["values"] if v is not None]
    if d["values"] and not all(v["kind"] == "String" and v["value"] == "" for v in d["values"]):
        d["state"] = "Value"
    return d

def predefined_props(ps):
    """IfcPreDefinedPropertySet (например, IfcDoorPanelProperties): простые атрибуты как свойства."""
    out = []
    decl = ifcopenshell.schema_by_name(ps.file.schema).declaration_by_name(ps.is_a())
    for i, a in enumerate(decl.all_attributes()):
        if a.name() in ("GlobalId", "OwnerHistory", "Name", "Description"): continue
        v = ps[i]
        if v is None or isinstance(v, (ifcopenshell.entity_instance, list, tuple)): continue
        t = a.type_of_attribute()
        tname = t.declared_type().name().upper() if hasattr(t, "declared_type") else str(t).upper()
        out.append({"name": a.name(), "fromType": False, "ifcType": tname, "state": "Value", "values": [val(v)]})
    return out

def pset_props(ps):
    if ps.is_a("IfcPropertySet"): return list(ps.HasProperties or [])
    if ps.is_a("IfcElementQuantity"): return list(ps.Quantities or [])
    if ps.is_a("IfcMaterialProperties") or ps.is_a("IfcProfileProperties"): return list(ps.Properties or [])
    if ps.is_a("IfcExtendedMaterialProperties"): return list(ps.ExtendedProperties or [])
    return []

def psets_of(e):
    merged = {}  # name -> {"qto":bool, "props": {name: data}}
    def add(ps, from_type, ifc):
        if ps is None or not getattr(ps, "Name", None): return
        entry = merged.setdefault(ps.Name, {"qto": ps.is_a("IfcElementQuantity"), "props": {}})
        if ps.is_a("IfcPreDefinedPropertySet"):
            for d in predefined_props(ps): entry["props"][d["name"]] = d
            return
        for p in pset_props(ps):
            if p.is_a("IfcComplexProperty") or p.is_a("IfcPhysicalComplexQuantity"):
                entry["props"][p.Name] = {"name": p.Name, "state": "NotReadable", "values": [], "ifcType": None, "fromType": from_type, "note": "complex"}
                continue
            entry["props"][p.Name] = prop_data(p, e.file, from_type)
    t = ue.get_type(e) if e.is_a("IfcObject") else None
    if t is not None:
        for ps in (t.HasPropertySets or []): add(ps, True, e.file)
    if e.is_a("IfcTypeObject"):
        for ps in (e.HasPropertySets or []): add(ps, False, e.file)
    for rel in getattr(e, "IsDefinedBy", []) or []:
        if rel.is_a("IfcRelDefinesByProperties"):
            d = rel.RelatingPropertyDefinition
            for ps in (d if isinstance(d, (list, tuple)) else [d]): add(ps, False, e.file)
    if e.is_a("IfcMaterialDefinition") or e.is_a("IfcProfileDef"):
        for ps in (getattr(e, "HasProperties", None) or []): add(ps, False, e.file)
    if e.is_a("IfcMaterial") and e.file.schema == "IFC2X3":
        for ps in e.file.by_type("IfcExtendedMaterialProperties"):
            if ps.Material == e: add(ps, False, e.file)
    return [{"name": n, "qto": v["qto"], "props": list(v["props"].values())} for n, v in merged.items()]

def attrs_of(e):
    out = {}
    info = e.get_info(recursive=False, include_identifier=False)
    for k, v in info.items():
        if k == "type": continue
        if v is None: out[k] = None
        elif isinstance(v, (list, tuple)): out[k] = {"kind": "Reference"} if len(v) else None
        elif isinstance(v, ifcopenshell.entity_instance): out[k] = {"kind": "Reference"}
        else:
            if isinstance(v, str) and v == "UNKNOWN":
                decl = ifcopenshell.schema_by_name(e.file.schema).declaration_by_name(e.is_a())
                types = [str(a.type_of_attribute()) for a in decl.all_attributes() if a.name() == k]
                out[k] = {"kind": "Logical", "value": None} if types and "LOGICAL" in types[0].upper() else {"kind": "String", "value": v}
            else:
                out[k] = val(v)
    return out

def export(path, out, products_only=False):
    ifc = ifcopenshell.open(path)
    objs = []
    for e in ifc:
        if products_only and not (e.is_a("IfcObjectDefinition") or e.is_a("IfcMaterialDefinition")):
            continue
        try:
            pt = ue.get_predefined_type(e) if hasattr(e, "PredefinedType") or e.is_a("IfcObject") or e.is_a("IfcTypeObject") else None
        except Exception:
            pt = None
        raw = getattr(e, "PredefinedType", None) if hasattr(e, "PredefinedType") else None
        o = {"id": e.id(), "key": getattr(e, "GlobalId", "") or "", "class": e.is_a().upper(),
             "predefined": pt if isinstance(pt, str) else None,
             "predefinedRaw": raw if isinstance(raw, str) and raw != pt else None,
             "name": (getattr(e, "Name", None) or "") if isinstance(getattr(e, "Name", None), str) else "",
             "attributes": attrs_of(e), "psets": psets_of(e) if (e.is_a("IfcObjectDefinition") or e.is_a("IfcMaterialDefinition") or e.is_a("IfcProfileDef")) else []}
        objs.append(o)
    json.dump({"schema": ifc.schema.upper().replace("IFC4X3", "IFC4X3_ADD2") if ifc.schema.upper().startswith("IFC4X3") else ifc.schema.upper(), "objects": objs}, open(out, "w", encoding="utf-8"), ensure_ascii=False)

if __name__ == "__main__":
    if sys.argv[1] == "--dir":
        src, dst = sys.argv[2], sys.argv[3]
        n = 0
        for f in sorted(glob.glob(os.path.join(src, "*", "*.ifc"))):
            rel = os.path.relpath(f, src); o = os.path.join(dst, rel[:-4] + ".json")
            os.makedirs(os.path.dirname(o), exist_ok=True)
            try: export(f, o); n += 1
            except Exception as ex: print("FAIL", rel, ex)
        print("exported", n)
    else:
        export(sys.argv[1], sys.argv[2], products_only="--products-only" in sys.argv)
