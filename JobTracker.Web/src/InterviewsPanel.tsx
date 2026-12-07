import { useEffect, useState, type FormEvent } from 'react'
import { createInterview, deleteInterview, getInterviews, updateInterview, type Interview, type InterviewRequest, type InterviewType, type JobApplication } from './api'

const interviewTypes: Record<InterviewType, string> = {
  Phone: 'Phone', Video: 'Video', InPerson: 'In person', Other: 'Other',
}
const dateFormatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })

function localDateTimeInput(date: Date): string {
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
}

type InterviewTarget = Pick<JobApplication, 'id' | 'companyName' | 'jobTitle'>
type Editor = { applicationId: number; interview?: Interview }
type ListResult = { key: string; items: Interview[] } | { key: string; error: string }

export function InterviewsPanel({ target, refreshCount, onClearTarget }: {
  target: InterviewTarget | null
  refreshCount: number
  onClearTarget: () => void
}) {
  const [upcoming, setUpcoming] = useState(true)
  const [revision, setRevision] = useState(0)
  const [result, setResult] = useState<ListResult | null>(null)
  const [editor, setEditor] = useState<Editor | null>(null)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const applicationId = target?.id
  const queryKey = `${applicationId ?? 'all'}:${upcoming}:${revision}:${refreshCount}`
  const visible = result?.key === queryKey ? result : null

  useEffect(() => {
    let active = true
    getInterviews(upcoming, applicationId).then((items) => {
      if (active) setResult({ key: queryKey, items })
    }).catch((failure: unknown) => {
      if (active) setResult({ key: queryKey, error: failure instanceof Error ? failure.message : 'Unable to load interviews.' })
    })
    return () => { active = false }
  }, [applicationId, upcoming, queryKey])

  const openEditor = (next: Editor | null) => {
    setError('')
    setMessage('')
    setEditor(next)
  }

  const handleSave = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!editor) return

    const form = new FormData(event.currentTarget)
    const input = (name: string) => String(form.get(name) ?? '').trim()
    const localDate = input('startsAt')
    const date = new Date(localDate)
    const original = editor.interview?.startsAt
    const unchanged = original && localDateTimeInput(new Date(original)) === localDate
    if (!unchanged && (Number.isNaN(date.getTime()) || localDateTimeInput(date) !== localDate)) {
      setError('Enter a valid date and time in your local time zone.')
      return
    }

    const request: InterviewRequest = {
      startsAt: unchanged ? original : date.toISOString(),
      type: input('type') as InterviewType,
      location: input('location') || null,
      meetingLink: input('meetingLink') || null,
      interviewer: input('interviewer') || null,
      notes: input('notes') || null,
    }
    setBusy(true)
    setError('')
    setMessage('')
    try {
      const saved = editor.interview
        ? await updateInterview(editor.interview.id, request)
        : await createInterview(editor.applicationId, request)
      if (new Date(saved.startsAt).getTime() < Date.now()) setUpcoming(false)
      setMessage(editor.interview ? 'Interview updated.' : 'Interview added.')
      setEditor(null)
      setRevision((value) => value + 1)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Unable to save the interview.')
    } finally {
      setBusy(false)
    }
  }

  const handleDelete = async (interview: Interview) => {
    if (!window.confirm(`Delete the interview for ${interview.jobTitle} at ${interview.companyName}?`)) return

    setBusy(true)
    setError('')
    setMessage('')
    try {
      await deleteInterview(interview.id)
      if (editor?.interview?.id === interview.id) setEditor(null)
      setMessage('Interview deleted.')
      setRevision((value) => value + 1)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Unable to delete the interview.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="applications-section" id="interviews" aria-labelledby="interviews-title">
      <div className="section-heading">
        <h2 id="interviews-title">Interviews</h2>
        {target && <button className="add-button" type="button" disabled={busy}
          onClick={() => openEditor({ applicationId: target.id })}>Add interview</button>}
      </div>
      {target ? <p className="interview-scope">
        <strong>{target.jobTitle} at {target.companyName}</strong>{' '}
        <button className="text-button" type="button" disabled={busy} onClick={onClearTarget}>Show all applications</button>
      </p> : <p className="list-message">To add an interview, choose Interviews on an application row.</p>}
      <div className="interview-actions interview-view" aria-label="Interview date filter" role="group">
        <button type="button" className="application-flag" aria-pressed={upcoming} onClick={() => setUpcoming(true)}>Upcoming</button>
        <button type="button" className="application-flag" aria-pressed={!upcoming} onClick={() => setUpcoming(false)}>All interviews</button>
      </div>

      {editor && (
        <section className="application-editor" aria-labelledby="interview-editor-title">
          <div className="editor-heading"><h3 id="interview-editor-title">{editor.interview ? 'Edit interview' : 'Add interview'}</h3></div>
          <form className="application-form" key={editor.interview?.id ?? 'new'} onSubmit={(event) => void handleSave(event)}>
            <label className="form-field">
              <span>Date and time ({dateFormatter.resolvedOptions().timeZone})</span>
              <input name="startsAt" type="datetime-local" required max="9999-12-31T23:59" disabled={busy}
                defaultValue={editor.interview ? localDateTimeInput(new Date(editor.interview.startsAt)) : ''} />
            </label>
            <label className="form-field"><span>Type</span>
              <select name="type" required defaultValue={editor.interview?.type ?? ''} disabled={busy}>
                <option value="" disabled>Choose a type</option>
                {Object.entries(interviewTypes).map(([type, label]) => <option value={type} key={type}>{label}</option>)}
              </select>
            </label>
            <label className="form-field"><span>Location</span>
              <input name="location" maxLength={200} defaultValue={editor.interview?.location ?? ''} disabled={busy} />
            </label>
            <label className="form-field"><span>Interviewer</span>
              <input name="interviewer" maxLength={200} defaultValue={editor.interview?.interviewer ?? ''} disabled={busy} />
            </label>
            <label className="form-field editor-wide"><span>Meeting link</span>
              <input name="meetingLink" type="url" maxLength={2048} defaultValue={editor.interview?.meetingLink ?? ''} disabled={busy} />
            </label>
            <label className="form-field editor-wide"><span>Notes</span>
              <textarea name="notes" maxLength={5000} rows={3} defaultValue={editor.interview?.notes ?? ''} disabled={busy} />
            </label>
            <div className="editor-actions editor-wide">
              <button type="submit" className="submit-button" disabled={busy}>{busy ? 'Saving…' : 'Save interview'}</button>
              <button type="button" className="filter-button" disabled={busy} onClick={() => openEditor(null)}>Cancel</button>
            </div>
          </form>
        </section>
      )}
      {error && <p className="notice-error" role="alert">{error}</p>}
      {message && <p className="form-success" role="status">{message}</p>}
      {!visible && <p className="list-message" role="status">Loading interviews…</p>}
      {visible && 'error' in visible && <p className="notice-error" role="alert">{visible.error}{' '}
        <button className="text-button" type="button" onClick={() => setRevision((value) => value + 1)}>Retry</button>
      </p>}
      {visible && 'items' in visible && (visible.items.length === 0
        ? <p className="list-message">{upcoming ? 'No upcoming interviews.' : 'No interviews added yet.'}</p>
        : <ul className="interview-list">
          {visible.items.map((interview) => (
            <li key={interview.id}>
              <div className="interview-details">
                <strong>{interview.jobTitle} at {interview.companyName}</strong>
                <span><time dateTime={interview.startsAt}>{dateFormatter.format(new Date(interview.startsAt))}</time> · {interviewTypes[interview.type]}</span>
                {interview.location && <span>{interview.location}</span>}
                {interview.interviewer && <span>Interviewer: {interview.interviewer}</span>}
                {interview.notes && <p>{interview.notes}</p>}
              </div>
              <div className="interview-actions">
                {interview.meetingLink && <a className="text-button" href={interview.meetingLink} target="_blank" rel="noreferrer">Meeting link</a>}
                <button className="text-button" type="button" disabled={busy}
                  onClick={() => openEditor({ applicationId: interview.applicationId, interview })}>Edit</button>
                <button className="text-button" type="button" disabled={busy} onClick={() => void handleDelete(interview)}>Delete</button>
              </div>
            </li>
          ))}
        </ul>)}
    </section>
  )
}
