"""All tunable settings in one place. Read from the repo-root .env, with sane defaults.

That one .env also configures the Next.js frontend and the .NET API, so every
key here except GOOGLE_API_KEY carries a PYRAG_ prefix (the API has its own
LLM_MODEL, for example).
"""

import os
from pathlib import Path
from typing import Optional

from dotenv import load_dotenv

BASE_DIR = Path(__file__).resolve().parent

load_dotenv(BASE_DIR.parent / ".env")


def _env(name: str, default=None):
    return os.getenv(f"PYRAG_{name}", default)


def _resolve(value, default: Path) -> Path:
    """Turn a path from .env into an absolute one.

    Relative values are anchored to the project folder, not the shell's current
    directory, so `python ingest.py` works no matter where it is run from.
    """
    if not value:
        return default
    path = Path(value).expanduser()
    return path if path.is_absolute() else (BASE_DIR / path)


# --- Step 1: PDF ---------------------------------------------------------
PDF_PATH = _resolve(_env("PDF_PATH"), BASE_DIR / "data" / "sample.pdf")

# --- Step 4: Chunking ----------------------------------------------------
CHUNK_SIZE = int(_env("CHUNK_SIZE", "1000"))
CHUNK_OVERLAP = int(_env("CHUNK_OVERLAP", "150"))

# --- Step 5: Embedding ---------------------------------------------------
GOOGLE_API_KEY = os.getenv("GOOGLE_API_KEY")

# Which embedding backend to use. Set this in .env - it is never hard-coded.
#   google      : Gemini embeddings (recommended). Needs GOOGLE_API_KEY with
#                 embedding quota. Best for large PDFs on a CPU-only machine.
#   huggingface : a local sentence-transformers model. No API key, no quota,
#                 no cost, but CPU-bound.
EMBEDDING_PROVIDER = _env("EMBEDDING_PROVIDER", "google").strip().lower()

KNOWN_PROVIDERS = ("google", "huggingface")

# Used only when PYRAG_EMBEDDING_MODEL is left unset in .env.
_DEFAULT_MODEL = {
    "google": "gemini-embedding-001",
    "huggingface": "sentence-transformers/all-MiniLM-L6-v2",
}
EMBEDDING_MODEL = (
    _env("EMBEDDING_MODEL", "").strip()
    or _DEFAULT_MODEL.get(EMBEDDING_PROVIDER, _DEFAULT_MODEL["google"])
)

# Gemini embedding models the kit knows about (with or without the "models/"
# prefix the API expects). Anything else is rejected early with a clear message.
KNOWN_GOOGLE_EMBEDDING_MODELS = (
    "gemini-embedding-001",
    "text-embedding-004",
    "embedding-001",
)

# None => detect the real dimension at runtime instead of hard-coding it.
EMBEDDING_DIM = int(_env("EMBEDDING_DIM") or 0) or None
EMBED_BATCH_SIZE = int(_env("EMBED_BATCH_SIZE", "90"))
# Gemini free tier allows ~100 embedded texts / minute; pause between batches so
# a large PDF does not trip a 429. Not needed for a local model.
EMBED_SLEEP = float(_env("EMBED_SLEEP", "60" if EMBEDDING_PROVIDER == "google" else "0"))

# --- Step 6: Qdrant ------------------------------------------------------
# Normal mode: connect to a Qdrant SERVER over HTTP, e.g.
# `docker run -p 6333:6333 qdrant/qdrant`.
QDRANT_URL = _env("QDRANT_URL", "http://localhost:6333")
QDRANT_API_KEY = _env("QDRANT_API_KEY") or None
_qdrant_path = _env("QDRANT_PATH")
# Optional fallback: embedded on-disk store (no server). Only the `python
# ingest.py` / `ask.py` CLIs can use it - the HTTP service (main.py) needs
# server mode. Leave PYRAG_QDRANT_PATH empty for normal mode.
QDRANT_PATH = str(_resolve(_qdrant_path, BASE_DIR / "qdrant_data")) if _qdrant_path else None
COLLECTION_NAME = _env("COLLECTION_NAME", "pdf_rag")

# --- Service authentication ----------------------------------------------
# Shared secret callers send as `X-Rag-Api-Key`. When set, every route
# except GET /health requires it; when empty the service is open to anyone who can
# reach the port (fine for a throwaway local trial, never for a deployment).
# Generate one with: python -c "import secrets; print(secrets.token_urlsafe(32))"
RAG_API_KEY = _env("API_KEY") or None

# --- Upload (POST /api/kb/{collection}/ingest) ----------------------------
# Sensible configurable ceiling - not unlimited.
MAX_UPLOAD_MB = int(_env("MAX_UPLOAD_MB", "200"))
# A PDF whose pages yield less text than this (after cleaning) is treated as
# scanned/image-based and rejected with a clear message instead of being indexed.
MIN_TEXT_CHARS = int(_env("MIN_TEXT_CHARS", "200"))

# --- Step 9: Retrieval ---------------------------------------------------
TOP_K = int(_env("TOP_K", "4"))

# --- Step 10: answering LLM ----------------------------------------------
# Which model writes the answers. Independent of the embedding provider above:
# answers can come from OpenAI while retrieval keeps Gemini embeddings.
#   google : Gemini chat model. Needs GOOGLE_API_KEY.
#   openai : OpenAI chat model. Needs PYRAG_OPENAI_API_KEY (or OPENAI_API_KEY).
LLM_PROVIDER = _env("LLM_PROVIDER", "google").strip().lower()
KNOWN_LLM_PROVIDERS = ("google", "openai")
_DEFAULT_LLM_MODEL = {"google": "gemini-2.5-flash", "openai": "gpt-4o-mini"}
LLM_MODEL = _env("LLM_MODEL", "").strip() or _DEFAULT_LLM_MODEL.get(LLM_PROVIDER, "gemini-2.5-flash")
OPENAI_API_KEY = _env("OPENAI_API_KEY") or os.getenv("OPENAI_API_KEY") or None
# Optional OpenAI-compatible endpoint (e.g. a proxy). Empty = api.openai.com.
OPENAI_BASE_URL = _env("OPENAI_BASE_URL") or None
# Empty = the model's default. Newer OpenAI models (e.g. gpt-6-luna) accept only
# their default and reject any other value, so the default is empty for openai.
_temperature = _env("TEMPERATURE", "0.2" if LLM_PROVIDER == "google" else "").strip()
TEMPERATURE = float(_temperature) if _temperature else None


# --- Multimodal PDFs (steps 2b, 2c, 4b; rag/asset_store.py) -----------------
def _flag(name: str, default: str) -> bool:
    return _env(name, default).strip().lower() not in ("0", "false", "no", "off")


# Off = the text-only pipeline exactly as before (no tables, figures or scans).
MULTIMODAL = _flag("MULTIMODAL", "true")
# The model that reads figures, charts, diagrams and scanned pages. Defaults to the
# answering model; set these to use a cheaper vision model (e.g. openai / gpt-5.4-mini).
VISION_PROVIDER = (_env("VISION_PROVIDER", "") or LLM_PROVIDER).strip().lower()
VISION_MODEL = (
    _env("VISION_MODEL", "").strip()
    or (LLM_MODEL if VISION_PROVIDER == LLM_PROVIDER else _DEFAULT_LLM_MODEL.get(VISION_PROVIDER, "gemini-2.5-flash"))
)
# Cost ceilings per document: figures past the first N, and scanned pages past the
# first N, are not sent to the vision model (they are counted as skipped).
MAX_FIGURES_PER_DOC = int(_env("MAX_FIGURES_PER_DOC", "60"))
MAX_SCAN_PAGES_PER_DOC = int(_env("MAX_SCAN_PAGES_PER_DOC", "40"))
VISION_CONCURRENCY = max(1, int(_env("VISION_CONCURRENCY", "4")))
# A picture or drawing smaller than this share of its page is an icon or ornament.
MIN_FIGURE_AREA = float(_env("MIN_FIGURE_AREA", "0.02"))
# Stored images: longest side in pixels and JPEG quality. Kept small on purpose:
# they live in Qdrant (<collection>__assets) next to the vectors.
ASSET_MAX_SIDE = int(_env("ASSET_MAX_SIDE", "1280"))
ASSET_JPEG_QUALITY = int(_env("ASSET_JPEG_QUALITY", "80"))
# Answering: attach the pictures behind the best-matching figures to the question,
# so the model reads the chart itself and not only its description.
ANSWER_IMAGES = _flag("ANSWER_IMAGES", "true")
MAX_ANSWER_IMAGES = int(_env("MAX_ANSWER_IMAGES", "3"))


def vision_api_key_problem() -> Optional[str]:
    """Why the vision model cannot be used, or None when it can."""
    if VISION_PROVIDER not in KNOWN_LLM_PROVIDERS:
        return f"PYRAG_VISION_PROVIDER='{VISION_PROVIDER}' is not valid (use {', '.join(KNOWN_LLM_PROVIDERS)})"
    if VISION_PROVIDER == "openai" and not OPENAI_API_KEY:
        return "PYRAG_VISION_PROVIDER=openai but PYRAG_OPENAI_API_KEY is not set"
    if VISION_PROVIDER == "google" and not GOOGLE_API_KEY:
        return "PYRAG_VISION_PROVIDER=google but GOOGLE_API_KEY is not set"
    return None


# --- Answer cache (rag/answer_cache.py) -------------------------------------
# Reuse the answer to a question asked before instead of calling the LLM again.
ANSWER_CACHE_ENABLED = _env("ANSWER_CACHE", "true").strip().lower() not in ("0", "false", "no", "off")
# Similarity needed when the wording differs (same language and numbers are always required).
ANSWER_CACHE_MIN_SIMILARITY = float(_env("ANSWER_CACHE_MIN_SIMILARITY", "0.97"))
# Cached answers older than this are not reused (they are also dropped when documents change).
ANSWER_CACHE_MAX_AGE_DAYS = int(_env("ANSWER_CACHE_MAX_AGE_DAYS", "30"))


def require_llm_api_key() -> None:
    """Fail early, with a clear message, on a bad answering-LLM setup."""
    if LLM_PROVIDER not in KNOWN_LLM_PROVIDERS:
        raise RuntimeError(
            f"PYRAG_LLM_PROVIDER='{LLM_PROVIDER}' is not valid. "
            f"Use one of: {', '.join(KNOWN_LLM_PROVIDERS)} (set it in .env)."
        )
    if LLM_PROVIDER == "openai":
        if not OPENAI_API_KEY:
            raise RuntimeError(
                "PYRAG_LLM_PROVIDER=openai but PYRAG_OPENAI_API_KEY is not set. Put your "
                "OpenAI API key in the repo-root .env (https://platform.openai.com/api-keys)."
            )
    else:
        require_api_key()


def require_api_key() -> None:
    if not GOOGLE_API_KEY:
        raise RuntimeError(
            "GOOGLE_API_KEY is not set. Put your Gemini API key in the repo-root "
            ".env (https://aistudio.google.com/app/apikey)."
        )


def google_embedding_model_name() -> str:
    """The model id the Google API expects, i.e. with a 'models/' prefix."""
    name = EMBEDDING_MODEL
    return name if name.startswith("models/") else f"models/{name}"


def validate_embedding_config() -> None:
    """Fail early, with a clear message, on a bad embedding setup in .env.

    Called at the start of step 5 so a typo in PYRAG_EMBEDDING_PROVIDER / PYRAG_EMBEDDING_MODEL
    surfaces here instead of as a deep library traceback later.
    """
    if EMBEDDING_PROVIDER not in KNOWN_PROVIDERS:
        raise RuntimeError(
            f"PYRAG_EMBEDDING_PROVIDER='{EMBEDDING_PROVIDER}' is not valid. "
            f"Use one of: {', '.join(KNOWN_PROVIDERS)} (set it in .env)."
        )

    if EMBEDDING_PROVIDER == "google":
        require_api_key()
        bare = EMBEDDING_MODEL
        if bare.startswith("models/"):
            bare = bare[len("models/"):]
        if bare not in KNOWN_GOOGLE_EMBEDDING_MODELS:
            raise RuntimeError(
                f"PYRAG_EMBEDDING_MODEL='{EMBEDDING_MODEL}' is not a known Gemini "
                f"embedding model. Try one of: "
                f"{', '.join(KNOWN_GOOGLE_EMBEDDING_MODELS)}. "
                "Recommended: gemini-embedding-001."
            )
