# Knowledge and Ask for many companies

BunonBrain runs **one** RAG service for every company, and each company's
documents stay private to that company.
This note explains how that works today, what this change adds, and what to do
when the number of companies grows.

## How it works

```
                        ┌──────────────── Python RAG service (one for all) ───────────────┐
 Company A asks  ──►    │  pdf_rag_<A>   (A's own documents)  ─┐                          │
                        │                                       ├─► best matches ─► answer │
                        │  pdf_rag       (shared library)     ─┘                          │
 Company B asks  ──►    │  pdf_rag_<B>   (B's own documents) + pdf_rag                    │
                        └──────────────────────────────────────────────────────────────────┘
```

- **One store per company.** Each company's documents are kept in their own
  Qdrant collection, `pdf_rag_<company id>`. BunonBrain's reference documents
  are kept in the shared library, `pdf_rag`, which every company reads.
- **A question searches two stores.** It searches the asker's company store
  plus the shared library, never another company's store
  (`PyRagOptions.ScopeFor`).
- **Who picks the company: the API, never the browser.**
  `KnowledgeScope.ResolveAsync` takes the company from the user's account.
  - A person reaches only the companies they belong to; any other company
    answers "not found".
  - Only a platform administrator can choose any company, or the shared library.
- **Everything around the answer is kept apart too.**

  | Item | How it is kept apart | Code |
  |---|---|---|
  | Cached answers ("no AI cost") | Kept per company store. A change to the shared library clears every company's cache. | `answer_cache`, `chat.answer_question` |
  | Chart and table pictures | `/api/ask/images/{company}/{id}` checks the company again. | `AskController.Image` |
  | Knowledge page list | Shows only the shared library plus your own companies. | `RagService.ListDocumentsAsync` |
  | Ask history | Stored per person. | `AskHistoryService` |

- **A new company needs no setup.** Its store is created the first time one of
  its documents is added. Until then its questions read the shared library.

## What this change adds

Before this change, only the Super Admin could add documents, for every company,
and nobody could remove one. With many companies that doesn't scale, so each
company now manages its own documents.

1. **A new permission, `knowledge.company.manage` ("Manage company documents").**
   - **Factory Admin** gets it automatically: that role holds every company-level
     permission.
   - A Factory Admin can add and remove documents **only for their own
     company**. Their uploads always go to their company and can never reach the
     shared library.
   - The shared library and reindexing stay with `knowledge.manage`, which is
     platform only (Super Admin).
2. **Delete: `DELETE /api/rag/documents/{id}`.** It removes a document everywhere
   it lives (`KnowledgeDocumentRemover`).

   | Where | What goes |
   |---|---|
   | RAG service | Ask's copy: chunks, pictures, and cached answers that could cite it. For a shared-library document, every company's cache. |
   | Database | The row and its chunks. An audit entry records who deleted what. |
   | File store | The uploaded PDF. |

   - Ask's copy is removed first. If the RAG service can't be reached, nothing
     is deleted and the page asks the user to try again (503). So Ask never keeps
     answering from a document that has disappeared from the Knowledge page.
   - The rules for who may delete what:

     | Caller | Result |
     |---|---|
     | Another company's admin | 404; the document's existence isn't revealed |
     | A Factory Admin, on a shared-library document | 403 |
     | Super Admin | can delete anything |
   - Race condition: a document deleted *while* the sync worker is copying it to
     Ask is removed from Ask again by the worker (`KnowledgeAskSync`).
3. **Knowledge page changes.**
   - A Factory Admin sees "Add document", and the "For" list shows only their
     companies.
   - The document drawer has "Delete document", with a confirmation dialog.
   - A shared-library document shows "BunonBrain manages it" instead of the
     Delete button.
   - Reindexing stays Super Admin only.
4. **Python RAG service.** `DELETE /api/kb/{collection}/documents/{id}` now:
   - checks the document id;
   - answers 503 when Qdrant fails;
   - takes `?shared=true`, which clears every company's cached answers.

Nothing changes for Ask itself, and no migration is needed. The new permission
is written to the `permissions` and `role_permissions` tables when the API
starts.

## When there are many companies

One Qdrant collection per company is the strongest separation: a missing filter
can never leak one company's chunks into another company's answer. It is the
right choice while the number of companies with documents stays in the tens.

Every collection has a fixed cost in Qdrant: memory, files, and an index on
`document_id`. At **hundreds** of companies, Qdrant's recommended layout is
**one collection with a `company_id` payload field** (`is_tenant` index), where
every search filters on it. Moving to it would mean:

- **Add the payload field.** Write `company_id` into each chunk's metadata at
  ingest (`api/ingest.py`, `step06_vector_store.py`). Create a keyword index on
  it with `is_tenant=true`.
- **Filter every search.** Search the one collection with
  `company_id IN (<company>, "shared")` instead of two collections
  (`chat.answer_question`). The answer cache stays keyed per company.
- **Keep the API unchanged.** `PyRagOptions` would send the company id instead
  of a collection name. `KnowledgeScope`, permissions and the Knowledge page
  don't change.
- **Move the data with a one-off copy.** Copy each `pdf_rag_<id>` into the new
  collection, adding `company_id`. Nothing needs re-embedding: the vectors stay
  the same.

**Recommendation:** keep one collection per company now, and revisit when about
**50 companies** have documents, or when the Qdrant Cloud plan's memory gets
tight. The switch is contained in the Python service plus `PyRagOptions`.

## Decisions for the reviewer

- **Document Controller role.** Should it also get "Manage company documents"?
  It manages documents but can't use Ask today, because it doesn't have
  `knowledge.view`. Left out for now.
- **Limits per company.** Reading a PDF's charts and scans with the vision model
  costs money per page.
  - Today each PDF is capped: 60 figures and 40 scanned pages
    (`PYRAG_MAX_FIGURES_PER_DOC`, `PYRAG_MAX_SCAN_PAGES_PER_DOC`), and 50 MB.
  - A monthly cap per company (documents or pages) isn't built. Add it if
    companies pay per plan.
- **Removing a company.** Companies are deactivated, never deleted, so their
  store stays. If companies are ever deleted for real, also call
  `DELETE /api/kb/pdf_rag_<id>` to remove the store.

## Tests

| Suite | Result |
|---|---|
| Python | 74 passed (4 new: delete route, shared delete clears every cache, bad input, store failure) |
| .NET, full suite with Docker | 3362 passed, 0 failed |

The 3 new database tests in `DbKnowledgeCompanyStoresTests` cover:

- a Factory Admin adding and deleting only their own company's documents
  (another company gets 404, a Factory Manager 403, the shared library 403);
  Super Admin deleting shared and company documents; the PDF file and chunks
  removed; the audit entry;
- nothing deleted while the RAG service is down (503);
- a document deleted while it was being copied to Ask doesn't stay in Ask.

The access matrix in `EndpointAccessMatrixTests` lists the new endpoint and the
widened upload permission.

A browser check against Supabase, with nothing written, confirmed the page for
each role:

| What | Factory Admin (NEXTGEN) | Super Admin |
|---|---|---|
| Add document | yes | yes |
| "For" choices | NEXTGEN only | every company plus the shared library |
| Reindex | hidden | yes |
| Shared-library document | a note, no Delete button | Delete button and its dialog |

Through the API, the Factory Admin got 403 deleting a shared document, 404
adding to another company, and 404 deleting an unknown document.
