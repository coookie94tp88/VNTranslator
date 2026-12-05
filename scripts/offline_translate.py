import json
import sys


def main():
    try:
        import argostranslate.translate as argos_translate
    except ImportError:
        for line in sys.stdin:
            line = line.strip()
            if not line:
                continue
            resp = {
                "ok": False,
                "error": (
                    "尚未安裝本機離線翻譯套件 (argostranslate)。"
                    "請在控制面板點擊「📦 安裝離線翻譯模型」，或改用「Google / Bing 免費翻譯（免 API Key）」。"
                ),
            }
            sys.stdout.write(json.dumps(resp, ensure_ascii=False) + "\n")
            sys.stdout.flush()
        return

    cache = {}

    def get_translator(from_code, to_code):
        key = (from_code, to_code)
        if key in cache:
            return cache[key]

        installed = argos_translate.get_installed_languages()
        lang_map = {lang.code: lang for lang in installed}

        src = lang_map.get(from_code)
        dst = lang_map.get(to_code)
        # Fallback between zt (Traditional) and zh (Simplified) if only one is installed
        if dst is None and to_code == "zt":
            dst = lang_map.get("zh")
        if dst is None and to_code == "zh":
            dst = lang_map.get("zt")

        if src is None or dst is None:
            return None

        tr = src.get_translation(dst)
        if tr is not None:
            cache[key] = ("direct", tr)
            return cache[key]

        # Pivot via English (e.g., ja -> en -> zt)
        en = lang_map.get("en")
        if en is not None and from_code != "en" and to_code != "en":
            t1 = src.get_translation(en)
            t2 = en.get_translation(dst)
            if t1 is not None and t2 is not None:
                cache[key] = ("pivot", t1, t2)
                return cache[key]

        return None

    for raw in sys.stdin:
        raw = raw.strip()
        if not raw:
            continue
        try:
            req = json.loads(raw)
            text = req.get("text", "")
            from_code = req.get("from", "ja")
            to_code = req.get("to", "zt")

            if not text.strip():
                resp = {"ok": True, "text": ""}
            else:
                tr = get_translator(from_code, to_code)
                if tr is None:
                    resp = {
                        "ok": False,
                        "error": (
                            f"尚未下載本機離線語言包 ({from_code} -> {to_code})。"
                            "請點擊「📦 安裝離線翻譯模型」下載日文/英文/繁中離線模型。"
                        ),
                    }
                elif tr[0] == "direct":
                    out = tr[1].translate(text)
                    resp = {"ok": True, "text": out}
                else:
                    mid = tr[1].translate(text)
                    out = tr[2].translate(mid)
                    resp = {"ok": True, "text": out}
        except Exception as ex:
            resp = {"ok": False, "error": f"本機離線翻譯錯誤：{ex}"}

        sys.stdout.write(json.dumps(resp, ensure_ascii=False) + "\n")
        sys.stdout.flush()


if __name__ == "__main__":
    main()
