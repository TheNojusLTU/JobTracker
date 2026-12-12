import { useEffect, useState, type FormEvent } from 'react'
import { deleteDocument, getDocuments, setDocumentAttachment, uploadDocument, type ApplicationDocument, type JobApplication } from './api'

type DocumentTarget = Pick<JobApplication, 'id' | 'companyName' | 'jobTitle'>

function documentSize(bytes: number): string {
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
  return `${Math.max(1, Math.round(bytes / 1024))} KB`
}

export function DocumentsPanel({ target, refreshCount, onClearTarget }: {
  target: DocumentTarget | null
  refreshCount: number
  onClearTarget: () => void
}) {
  const [documents, setDocuments] = useState<ApplicationDocument[] | null>(null)
  const [revision, setRevision] = useState(0)
  const [loadError, setLoadError] = useState('')
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    let active = true
    getDocuments().then((items) => {
      if (!active) return
      setDocuments(items)
      setLoadError('')
    }).catch((failure: unknown) => {
      if (active) setLoadError(failure instanceof Error ? failure.message : 'Unable to load documents.')
    })

    return () => { active = false }
  }, [revision, refreshCount])

  const changeDocument = async (action: () => Promise<void>, success: string) => {
    setBusy(true)
    setError('')
    setMessage('')
    try {
      await action()
      setMessage(success)
      setRevision((value) => value + 1)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Unable to update the document.')
    } finally {
      setBusy(false)
    }
  }

  const handleUpload = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const form = event.currentTarget
    const file = new FormData(form).get('file')
    if (!(file instanceof File) || file.size === 0) {
      setError('Choose a non-empty PDF or DOCX file.')
      return
    }

    void changeDocument(async () => {
      await uploadDocument(file, target?.id ?? null)
      form.reset()
    }, target ? 'Document uploaded and attached.' : 'Document uploaded.')
  }

  const handleAttachment = (document: ApplicationDocument, applicationId: number | null) => {
    void changeDocument(async () => {
      await setDocumentAttachment(document.id, applicationId)
    }, applicationId === null ? 'Document detached.' : 'Document attached.')
  }

  const handleDelete = (document: ApplicationDocument) => {
    if (window.confirm(`Delete “${document.fileName}”?`)) {
      void changeDocument(() => deleteDocument(document.id), 'Document deleted.')
    }
  }

  return (
    <section className="applications-section" id="documents" aria-labelledby="documents-title">
      <div className="section-heading"><h2 id="documents-title">Documents</h2></div>
      {target && (
        <p className="document-target">
          Attaching to <strong>{target.jobTitle} at {target.companyName}</strong>{' '}
          <button className="text-button" type="button" onClick={onClearTarget}>Clear selection</button>
        </p>
      )}
      <form className="document-upload" onSubmit={handleUpload}>
        <label htmlFor="document-file">CV or document</label>
        <p id="document-file-hint" className="import-hint">PDF or DOCX, up to 5 MB.</p>
        <div>
          <input id="document-file" name="file" type="file" accept=".pdf,.docx" aria-describedby="document-file-hint" disabled={busy} required />
          <button type="submit" className="add-button" disabled={busy}>{target ? 'Upload and attach' : 'Upload'}</button>
        </div>
      </form>
      {loadError && <p className="notice-error" role="alert">{loadError}{' '}
        <button className="text-button" type="button" onClick={() => setRevision((value) => value + 1)}>Retry</button>
      </p>}
      {error && <p className="notice-error" role="alert">{error}</p>}
      {message && <p className="form-success" role="status">{message}</p>}
      {!documents && !loadError && <p className="list-message" role="status">Loading documents…</p>}
      {documents?.length === 0 && <p className="list-message">No documents uploaded yet.</p>}
      {documents && documents.length > 0 && (
        <ul className="document-list">
          {documents.map((document) => (
            <li key={document.id}>
              <div className="document-details">
                <strong>{document.fileName}</strong>
                <span>{documentSize(document.sizeBytes)} · {document.applicationId === null
                  ? 'Unattached'
                  : `${document.jobTitle} at ${document.companyName}`}</span>
              </div>
              <div className="document-actions">
                {target && target.id !== document.applicationId && (
                  <button className="text-button" type="button" disabled={busy} onClick={() => handleAttachment(document, target.id)}>
                    {document.applicationId === null ? 'Attach' : 'Move here'}
                  </button>
                )}
                {document.applicationId !== null && (
                  <button className="text-button" type="button" disabled={busy} onClick={() => handleAttachment(document, null)}>Detach</button>
                )}
                <a className="text-button" href={`/api/documents/${document.id}/download`} download={document.fileName}>Download</a>
                <button className="text-button" type="button" disabled={busy} onClick={() => handleDelete(document)}>Delete</button>
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
