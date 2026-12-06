"""Installs ONLY the packages of requirements.txt that cv_env does not have. Never changes torch or numpy."""
import importlib.util, subprocess, sys, tempfile
from importlib import metadata
from pathlib import Path

HERE = Path(__file__).resolve().parent
IMPORT_NAMES = {"opencv-python": "cv2", "pillow": "PIL", "python-multipart": "multipart", "python-dotenv": "dotenv",
                "scikit-image": "skimage", "scikit-learn": "sklearn", "pydantic-settings": "pydantic_settings"}
wanted = dict(line.split("#")[0].strip().split("==") for line in (HERE / "requirements.txt").read_text().splitlines()
              if "==" in line.split("#")[0])
missing = [n for n in wanted if importlib.util.find_spec(IMPORT_NAMES.get(n, n.replace("-", "_"))) is None]
print("already installed: %d of %d" % (len(wanted) - len(missing), len(wanted)))
if missing and "--check" not in sys.argv:
    keep = Path(tempfile.gettempdir()) / "aerosentry-keep.txt"
    lines = []
    for name in ("torch", "torchvision", "numpy"):
        try:
            lines.append("%s==%s\n" % (name, metadata.version(name).split("+")[0]))
        except metadata.PackageNotFoundError:
            pass
    keep.write_text("".join(lines))
    pip = [sys.executable, "-m", "pip", "install", "-c", str(keep)]
    for name in missing:
        if subprocess.run(pip + ["%s==%s" % (name, wanted[name])]).returncode != 0 and subprocess.run(pip + [name]).returncode != 0:
            sys.exit("could not install " + name)
elif missing:
    print("missing:", ", ".join(missing))
