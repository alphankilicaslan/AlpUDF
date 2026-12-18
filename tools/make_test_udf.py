# AlpUDF test belgesi uretir: tum desteklenen ozellikleri iceren, tamamen uydurma icerikli UDF.
# Kullanim: python make_test_udf.py <cikti.udf> <logo.png>
import base64, sys, zipfile
from xml.sax.saxutils import quoteattr

out, logo = sys.argv[1], sys.argv[2]
text = []
paras = []   # (para_attrs, [(tag, attrs, s)]) veya ("table", ...)
pos = 0

def run(s, **a):
    global pos
    text.append(s); r = (a.pop("tag", "content"), a, pos, len(s)); pos += len(s); return r

def para(runs, **a):
    global pos
    text.append("\n"); last = runs[-1]
    runs[-1] = (last[0], last[1], last[2], last[3] + 1); pos += 1
    return ("p", a, runs)

def P(s, **a):
    ra = {k: a.pop(k) for k in list(a) if k in ("bold", "italic", "underline", "size", "foreground")}
    return para([run(s, **ra)], **a)

def cell(*ps): return list(ps)

blocks = []
blocks.append(P("T.C.", bold="true", size="12", Alignment="1"))
blocks.append(P("ALPUDF DENEME MAHKEMESİ", bold="true", size="12", Alignment="1"))
blocks.append(P("", size="12"))
blocks.append(P("TEST BELGESİ — TÜM ÖZELLİKLER", bold="true", size="14", Alignment="1", foreground="-14728978"))
blocks.append(P("", size="12"))
blocks.append(("table", {"columnCount": "2", "columnSpans": "35,65", "border": "borderNone"}, [
    [cell(P("DOSYA NO", bold="true")), cell(P(": 2026/0001 Esas (örnektir)"))],
    [cell(P("DAVACI", bold="true")), cell(P(": Örnek Kişi — Çiçek Mah. Güneş Sk. No:1 Muğla"))],
    [cell(P("DAVALI", bold="true")), cell(P(": Deneme Şirketi A.Ş."))],
]))
blocks.append(P("", size="12"))
blocks.append(para([run("Biçimler: ", bold="true"), run("kalın", bold="true"), run(", "), run("italik", italic="true"),
                    run(", "), run("altı çizili", underline="true"), run(", "), run("kırmızı", foreground="-65536"),
                    run(", "), run("büyük", size="16"), run(" ve "), run("küçük", size="8"), run(" yazı.")], FirstLineIndent="28.0"))
blocks.append(P("Türkçe karakterler: ç ğ ı İ ö ş ü Ç Ğ Ö Ş Ü — { süslü } \\ ters bölü", Alignment="0"))
blocks.append(P("Sola hizalı paragraf.", Alignment="0"))
blocks.append(P("Ortalanmış paragraf.", Alignment="1"))
blocks.append(P("Sağa hizalı paragraf.", Alignment="2"))
lorem = ("Bu paragraf iki yana yaslı olarak görünmelidir. Metin yeterince uzun olduğunda satırlar sayfa genişliğine "
         "yayılır ve sağ kenar düzgün hizalanır. Bu belge yalnızca AlpUDF uygulamasını denemek için oluşturulmuştur, "
         "içindeki kişi, kurum ve dosya bilgileri tamamen uydurmadır. ")
blocks.append(P(lorem * 2, Alignment="3", FirstLineIndent="28.0"))
blocks.append(para([run("Sekme durakları:", bold="true"), run("\t", tag="tab"), run("Ortada"), run("\t", tag="tab"), run("Sağda")],
                   TabSet="240.0:2:0,480.0:1:1"))
blocks.append(P("Girintili paragraf (sol 60 pt).", LeftIndent="60.0"))
blocks.append(P("", size="12"))
blocks.append(("table", {"columnCount": "3", "columnSpans": "1,2,1", "border": "borderCell"}, [
    [cell(P("Sıra", bold="true", Alignment="1")), cell(P("Açıklama", bold="true", Alignment="1")), cell(P("Tutar", bold="true", Alignment="1"))],
    [cell(P("1", Alignment="1")), cell(P("Harç (örnek)")), cell(P("1.250,00 TL", Alignment="2"))],
    [cell(P("2", Alignment="1")), cell(P("Bilirkişi ücreti (örnek)")), cell(P("3.000,00 TL", Alignment="2"))],
    [cell(P("", Alignment="1")), cell(P("TOPLAM", bold="true")), cell(P("4.250,00 TL", bold="true", Alignment="2"))],
]))
blocks.append(P("", size="12"))
blocks.append(para([run("Resim:  "), run(" ", tag="image")], Alignment="1"))
for i in range(1, 41):
    blocks.append(P(f"{i}. Sayfalama denemesi için satır. Bu satırlar belgenin birden fazla sayfaya taşmasını sağlar.", Alignment="3"))
blocks.append(P("", size="12"))
blocks.append(("table", {"columnCount": "2", "columnSpans": "1,1", "border": "borderNone"}, [
    [cell(P("Örnek Hâkim", Alignment="1"), P("e-imzalıdır", italic="true", foreground="-6750157", Alignment="1")),
     cell(P("Örnek Katip", Alignment="1"), P("e-imzalıdır", italic="true", foreground="-6750157", Alignment="1"))],
]))
footer = [P("Bu belge AlpUDF test belgesidir. Gerçek bir yargı evrakı değildir.", size="9", Alignment="1")]

logo_b64 = base64.b64encode(open(logo, "rb").read()).decode()

def attrs(d): return "".join(f" {k}={quoteattr(str(v))}" for k, v in d.items())

def render_p(b):
    _, pa, runs = b
    pa = {"Alignment": "0", "SpaceAbove": "1.0", "SpaceBelow": "1.0", "family": "Times New Roman", "size": "12", **pa}
    inner = []
    for tag, a, off, ln in runs:
        a = {"family": "Times New Roman", "size": pa.get("size", "12"), **a, "startOffset": off, "length": ln}
        if tag == "image": a["imageData"] = logo_b64
        inner.append(f"<{tag}{attrs(a)} />")
    return f"<paragraph{attrs(pa)}>{''.join(inner)}</paragraph>"

def render(b):
    if b[0] == "p": return render_p(b)
    _, ta, rows = b
    rs = "".join("<row>" + "".join("<cell>" + "".join(render_p(p) for p in c) + "</cell>" for c in r) + "</row>" for r in rows)
    return f"<table{attrs(ta)}>{rs}</table>"

body = "".join(render(b) for b in blocks)
foot = "<footer>" + "".join(render_p(p) for p in footer) + "</footer>"
full = "".join(text)
xml = ('<?xml version="1.0" encoding="UTF-8" ?>\n<template format_id="1.8">\n'
       f"<content><![CDATA[{full}]]></content>"
       '<properties><pageFormat mediaSizeName="1" leftMargin="42.5" rightMargin="42.5" topMargin="42.5" bottomMargin="28.3" paperOrientation="1" headerFOffset="20.0" footerFOffset="20.0" /></properties>\n'
       f"<elements resolver=\"hvl-default\">{body}{foot}</elements>\n"
       '<styles><style name="default" family="Dialog" size="12" /><style name="hvl-default" family="Times New Roman" size="12" /></styles>\n'
       "</template>")
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("content.xml", xml.encode("utf-8"))
    z.writestr("documentproperties.xml", '<?xml version="1.0" encoding="UTF-8"?><properties><entry key="olusturan">AlpUDF test</entry></properties>')
print(out, len(full), "karakter")
