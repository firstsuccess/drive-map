import concurrent.futures
import json
import pathlib
import re
import time
import urllib.parse
import urllib.request

root = pathlib.Path(__file__).resolve().parent.parent
lines = (root / "src/Languages/en.txt").read_text(encoding="utf-8").splitlines()
entries = [line.split("=", 1) for line in lines if "=" in line]
languages = ["zh-TW", "ko", "fr", "de", "es", "pt-BR", "ru", "th", "vi", "id", "ms", "mn"]
protected = {"Language", "Product"}


def translate(language):
    output = []
    for key, value in entries:
        if key in protected:
            output.append((key, value))
            continue
        masked = re.sub(r"\{(\d+)\}", lambda m: " MONJAVALUE" + m[1] + "TOKEN ", value)
        url = "https://translate.googleapis.com/translate_a/single?" + urllib.parse.urlencode(
            {"client": "gtx", "sl": "en", "tl": language, "dt": "t", "q": masked})
        for attempt in range(4):
            try:
                request = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
                with urllib.request.urlopen(request, timeout=25) as response:
                    data = json.load(response)
                translated = "".join(part[0] for part in data[0] if part[0])
                translated = re.sub(r"MONJAVALUE\s*(\d+)\s*TOKEN", lambda m: "{" + m[1] + "}", translated,
                                    flags=re.IGNORECASE)
                translated = translated.replace("\r", " ").replace("\n", " ").strip()
                expected = sorted(re.findall(r"\{\d+\}", value))
                if not translated or sorted(re.findall(r"\{\d+\}", translated)) != expected:
                    raise ValueError("placeholder mismatch")
                output.append((key, translated))
                break
            except Exception:
                if attempt == 3:
                    output.append((key, value))
                    print(f"{language}: English fallback for {key}", flush=True)
                else:
                    time.sleep(attempt + 1)
    path = root / "src/Languages" / (language + ".txt")
    path.write_text("".join(f"{key}={value}\n" for key, value in output), encoding="utf-8")
    print(f"{language}: {len(output)} entries", flush=True)


with concurrent.futures.ThreadPoolExecutor(max_workers=12) as executor:
    list(executor.map(translate, languages))
