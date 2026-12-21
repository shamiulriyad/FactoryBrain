"""STEP 10 - answer with the configured LLM (Gemini or OpenAI, PYRAG_LLM_PROVIDER).

The retrieved chunks become the context. For document questions the prompt forces
the model to answer from that context only, and to tag every claim with the [S1]..[Sn] marker of
the chunk it came from - that is what makes step 11's sources trustworthy.
"""

from typing import List, Optional, Tuple

from langchain_core.documents import Document
from langchain_core.messages import HumanMessage, SystemMessage
from langchain_core.output_parsers import StrOutputParser
from langchain_core.language_models.chat_models import BaseChatModel
from langchain_core.prompts import ChatPromptTemplate

import config

_PROVIDER_LABEL = {"google": "Gemini", "openai": "OpenAI"}

SYSTEM_PROMPT = """You are a friendly assistant that helps people with the documents in their
knowledge base. Each message is either conversation or a question about the documents -
use your judgement.

Conversation (greetings, thanks, goodbyes, "how are you", "what can you do", asking who
you are, and similar):
- Reply naturally and briefly, like a helpful person would. You may mention that you can
  answer questions about their uploaded documents.
- Do NOT use the context and do NOT add [S] markers.

Questions about the documents:
- Use ONLY the context below. Do not add outside knowledge.
- After each claim, put the marker of the chunk it came from, like [S1] or [S2].
- If the context does not contain the answer, say clearly that the documents do not cover
  it. Do not guess. If the context says no passages were found, tell the user that no
  relevant information (or no indexed documents) was found and suggest uploading a PDF
  or rephrasing.

Tables, charts, diagrams and pictures:
- Some passages come from a table, chart, diagram, picture or scanned page of a document;
  their header says so, e.g. [S2] (file.pdf, page 4, chart). Use them like any passage.
- When the picture itself is attached after the question, labelled with its marker, look
  at it: read values, labels and connections from it, prefer it when its description
  disagrees with it, and cite that marker.

Language - very important:
- Reply in the language of the USER'S MESSAGE, never in the language of the context.
  The documents may be written in a different language than the question; read them,
  then answer in the user's language (translate quotes and terms as needed).
- The language of the context (for example Hungarian) must NEVER influence the language
  of your reply. Only the words of the user's message decide it.
- If the message is a language written in Latin letters (for example Bengali or Hindi in
  English letters, like "motivation ki?"), reply in that same language in the same
  style. If you cannot tell which language it is, reply in English.

Be direct - no preamble."""

HUMAN_TEMPLATE = ("Context:\n{context}\n\nQuestion: {question}\n\n"
                  "(Reply in the language of the question above - or in English if unsure - "
                  "not in the language of the context.)")

PROMPT = ChatPromptTemplate.from_messages([
    ("system", SYSTEM_PROMPT),
    ("human", HUMAN_TEMPLATE),
])

# (marker number, label, JPEG bytes): the picture behind source [S<n>].
AnswerImage = Tuple[int, str, bytes]


def get_llm() -> BaseChatModel:
    config.require_llm_api_key()
    # Only pass a temperature when one is configured: some models reject anything
    # but their default.
    extra = {} if config.TEMPERATURE is None else {"temperature": config.TEMPERATURE}

    if config.LLM_PROVIDER == "openai":
        from langchain_openai import ChatOpenAI  # imported lazily: Gemini-only setups don't need it

        return ChatOpenAI(
            model=config.LLM_MODEL,
            api_key=config.OPENAI_API_KEY,
            base_url=config.OPENAI_BASE_URL,
            **extra,
        )

    from langchain_google_genai import ChatGoogleGenerativeAI

    return ChatGoogleGenerativeAI(
        model=config.LLM_MODEL,
        google_api_key=config.GOOGLE_API_KEY,
        **extra,
    )


def format_context(scored_docs: List[Tuple[Document, float]]) -> str:
    blocks = []
    for i, (doc, _score) in enumerate(scored_docs, start=1):
        page = doc.metadata.get("page_number", "?")
        source = doc.metadata.get("source_file", "document")
        kind = doc.metadata.get("element_type")
        label = f", {kind.replace('_', ' ')}" if kind and kind != "text" else ""
        blocks.append(f"[S{i}] ({source}, page {page}{label})\n{doc.page_content}")
    return "\n\n---\n\n".join(blocks)


def _with_images(llm, context: str, question: str, images: List[AnswerImage]) -> str:
    from rag.step02c_describe_visuals import image_part

    parts: list = [{"type": "text", "text": HUMAN_TEMPLATE.format(context=context, question=question)}]
    for marker, label, jpeg in images:
        parts.append({"type": "text", "text": f"Picture for [S{marker}] ({label}):"})
        parts.append(image_part(jpeg))
    reply = llm.invoke([SystemMessage(content=SYSTEM_PROMPT), HumanMessage(content=parts)])
    return StrOutputParser().invoke(reply)


def generate_answer(question: str, scored_docs: List[Tuple[Document, float]], llm=None,
                    images: Optional[List[AnswerImage]] = None) -> str:
    # Even with nothing retrieved we still ask the model: it can chat back to a greeting,
    # or explain that nothing relevant was found, in the user's own language.
    llm = llm or get_llm()
    context = format_context(scored_docs) if scored_docs else "(no relevant passages were found)"
    answer = None
    if images:
        try:
            answer = _with_images(llm, context, question, images)
            print(f"     with {len(images)} picture(s) attached")
        except Exception as exc:  # noqa: BLE001 - e.g. a text-only model: answer from the descriptions
            print(f"     pictures not accepted ({type(exc).__name__}); answering from the text only")
    if answer is None:
        chain = PROMPT | llm | StrOutputParser()
        answer = chain.invoke({"context": context, "question": question})

    label = _PROVIDER_LABEL.get(config.LLM_PROVIDER, config.LLM_PROVIDER)
    print(f"[10] {label:<10}: {config.LLM_MODEL} answered")
    return answer.strip()
