"""Ingestion pipeline - steps 1 to 6 (with 2b-2c-4b for tables, figures and scans).

    python ingest.py                       # uses PYRAG_PDF_PATH from .env
    python ingest.py --pdf data/book.pdf
    python ingest.py --pdf data/book.pdf --recreate
"""

import argparse

import config
from rag.step01_load_pdf import load_pdf
from rag import asset_store
from rag.multimodal import build_pdf_chunks
from rag.step02_extract_text import extract_text
from rag.step02c_describe_visuals import get_vision_llm
from rag.step05_embedding import get_embeddings
from rag.step06_vector_store import store_chunks


def main() -> None:
    parser = argparse.ArgumentParser(description="Index a PDF into Qdrant.")
    parser.add_argument("--pdf", default=str(config.PDF_PATH))
    parser.add_argument("--recreate", action="store_true",
                        help="drop the collection first (use after changing the model or PDF)")
    args = parser.parse_args()

    print("--- INGEST -------------------------------------------------")
    pdf_path = load_pdf(args.pdf)                                   # 1
    pages = extract_text(pdf_path)                                  # 2
    built = build_pdf_chunks(                                       # 2b-2c, 3, 4, 4b
        pdf_path, pages, filename=pdf_path.name,
        chunk_size=config.CHUNK_SIZE, chunk_overlap=config.CHUNK_OVERLAP,
        vision_llm=get_vision_llm(),
    )
    embeddings = get_embeddings()                                   # 5
    # The CLI's collection holds one PDF, keyed by its file name.
    for chunk in built.chunks:
        chunk.metadata["document_id"] = pdf_path.name
    if args.recreate:
        asset_store.delete_collection(config.COLLECTION_NAME)
    asset_store.put_many(config.COLLECTION_NAME, pdf_path.name, built.assets)
    store_chunks(built.chunks, embeddings, config.COLLECTION_NAME, recreate=args.recreate)  # 6
    print(f"    {built.counts()}")

    print("\nDone. Now ask something:  python ask.py \"your question\"")


if __name__ == "__main__":
    main()
