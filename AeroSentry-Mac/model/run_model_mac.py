"""Starts the wall model on this Mac (port 8011).
The model files are used exactly as they are. The only difference, made while it starts: the LSTM check runs on the
processor (CPU) instead of the Apple graphics chip, because that is faster here. YOLO stays on the graphics chip."""
import os, sys
os.environ.setdefault("PYTORCH_ENABLE_MPS_FALLBACK", "1")
sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
BACKEND = os.path.join(HERE, "backend")
os.chdir(BACKEND)
sys.path.insert(0, BACKEND)

import torch
import uvicorn
from app.main import app
from app.services.ml_inference import registry


class LstmOnCpu(torch.nn.Module):
    def __init__(self, model):
        super().__init__()
        self.model = model.to("cpu").eval()

    def forward(self, *inputs):
        cpu_inputs = []
        for item in inputs:
            cpu_inputs.append(item.to("cpu"))
        return self.model(*cpu_inputs)


original_load = registry.load


def load_then_move_lstm():
    original_load()
    registry.lstm = LstmOnCpu(registry.lstm)
    print("LSTM check moved to the processor (CPU); YOLO stays on", registry.device, flush=True)


registry.load = load_then_move_lstm
uvicorn.run(app, host="127.0.0.1", port=8011)
