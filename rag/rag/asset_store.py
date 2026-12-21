"""Pictures behind table/figure/scan chunks - a side collection `<collection>__assets`.

Like the answer cache (`<collection>__answers`), the store lives in the same Qdrant
as the vectors, so it needs no new service or credentials, survives restarts of
this service, and is per Knowledge Base: a company's pictures sit next to that
company's chunks and nowhere else. Points carry no vector; the JPEG is in the
payload, kept on disk (`on_disk_payload`) rather than in Qdrant's memory.

Used for two things: attaching a chart's picture to the answering model's prompt
(api/chat.py), and showing it with the answer (GET /api/kb/{c}/assets/{id}).
"""

from __future__ import annotations

import base64
import re
import time
from typing import Iterable, Optional, Tuple

ASSET_SUFFIX = "__assets"
DOCUMENT_FIELD = "document_id"
_ASSET_ID_RE = re.compile(r"^[0-9a-f]{32}$")
# Qdrant's request limit is 32 MB; a few pictures per request stays far below it.
_BATCH = 8


def asset_collection(collection_name: str) -> str:
    return f"{collection_name}{ASSET_SUFFIX}"


def is_valid_asset_id(asset_id: str) -> bool:
    return bool(_ASSET_ID_RE.fullmatch(asset_id or ""))


def _point_id(asset_id: str) -> str:
    # Qdrant ids are UUIDs or integers; a 32-hex asset id is a UUID without dashes.
    return f"{asset_id[:8]}-{asset_id[8:12]}-{asset_id[12:16]}-{asset_id[16:20]}-{asset_id[20:]}"


def _client():
    from rag.step06_vector_store import get_client  # local import: step06 imports this module
    return get_client()


def _ensure(client, name: str) -> None:
    if client.collection_exists(name):
        return
    from qdrant_client.http.models import Distance, PayloadSchemaType, VectorParams

    try:
        client.create_collection(name, vectors_config={}, on_disk_payload=True)
    except Exception:  # noqa: BLE001 - an older server wants a vector: give it a 1-dim one
        client.create_collection(name, vectors_config=VectorParams(size=1, distance=Distance.DOT),
                                 on_disk_payload=True)
    client.create_payload_index(name, field_name=DOCUMENT_FIELD, field_schema=PayloadSchemaType.KEYWORD)


def put_many(collection_name: str, document_id: str, assets: Iterable[Tuple[str, bytes, dict]]) -> int:
    """Store (asset_id, jpeg, info) pictures for one document. Returns how many."""
    from qdrant_client.http.models import PointStruct

    items = list(assets)
    if not items:
        return 0
    client = _client()
    name = asset_collection(collection_name)
    _ensure(client, name)
    one_dim = _needs_vector(client, name)
    for start in range(0, len(items), _BATCH):
        points = []
        for asset_id, jpeg, info in items[start:start + _BATCH]:
            payload = {**info, DOCUMENT_FIELD: document_id, "mime": "image/jpeg",
                       "data": base64.b64encode(jpeg).decode(), "created_at": time.time()}
            points.append(PointStruct(id=_point_id(asset_id), vector=[1.0] if one_dim else {}, payload=payload))
        client.upsert(name, points=points)
    return len(items)


def _needs_vector(client, name: str) -> bool:
    try:
        vectors = client.get_collection(name).config.params.vectors
        return hasattr(vectors, "size")
    except Exception:  # noqa: BLE001
        return False


def get(collection_name: str, asset_id: str) -> Optional[Tuple[bytes, str]]:
    """(bytes, mime) of one picture in this Knowledge Base, or None."""
    if not is_valid_asset_id(asset_id):
        return None
    client = _client()
    name = asset_collection(collection_name)
    if not client.collection_exists(name):
        return None
    found = client.retrieve(name, ids=[_point_id(asset_id)], with_payload=True, with_vectors=False)
    if not found:
        return None
    payload = found[0].payload or {}
    try:
        return base64.b64decode(payload.get("data", "")), payload.get("mime", "image/jpeg")
    except ValueError:
        return None


def delete_document(collection_name: str, document_id: str) -> None:
    """Remove one document's pictures. Never raises: a leftover picture is harmless."""
    try:
        from qdrant_client.http.models import FieldCondition, Filter, MatchValue

        client = _client()
        name = asset_collection(collection_name)
        if client.collection_exists(name):
            client.delete(name, points_selector=Filter(must=[
                FieldCondition(key=DOCUMENT_FIELD, match=MatchValue(value=document_id))]))
    except Exception as exc:  # noqa: BLE001
        print(f"[assets] delete skipped: {type(exc).__name__}: {exc}")


def delete_collection(collection_name: str) -> None:
    try:
        client = _client()
        name = asset_collection(collection_name)
        if client.collection_exists(name):
            client.delete_collection(name)
    except Exception as exc:  # noqa: BLE001
        print(f"[assets] drop skipped: {type(exc).__name__}: {exc}")
