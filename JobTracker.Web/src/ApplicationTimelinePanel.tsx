import { useEffect, useState, type FormEvent } from 'react'
import { addApplicationNote, getApplicationTimeline, type ApplicationTimeline, type JobApplication } from './api'

const dateFormatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })
type TimelineResult = { key: string; timeline: ApplicationTimeline } | { key: string; error: string }

export function ApplicationTimelinePanel({ application, refreshCount, onClose }: {
  application: JobApplication
  refreshCount: number
  onClose: () => void
}) {
  const [result, setResult] = useState<TimelineResult | null>(null)
  const [revision, setRevision] = useState(0)
  const [note, setNote] = useState('')
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState('')
  const [message, setMessage] = useState('')
  const queryKey = `${refreshCount}:${revision}`
  const visible = result?.key === queryKey ? result : null
  const timeline = visible && 'timeline' in visible ? visible.timeline : null

  useEffect(() => {
    let active = true
    getApplicationTimeline(application.id).then((value) => {
      if (active) setResult({ key: queryKey, timeline: value })
    }).catch((failure: unknown) => {
      if (active) setResult({ key: queryKey, error: failure instanceof Error ? failure.message : 'Unable to load the timeline.' })
    })
    return () => { active = false }
  }, [application.id, queryKey])

  const handleSave = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!note.trim() || saving) return

    setSaving(true)
    setSaveError('')
    setMessage('')
    try {
      await addApplicationNote(application.id, note.trim())
      setNote('')
      setMessage('Note added.')
      setRevision((value) => value + 1)
    } catch (failure) {
      setSaveError(failure instanceof Error ? failure.message : 'Unable to save the note.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <>
      <div className="section-heading">
        <h2 id="timeline-title">Application timeline</h2>
        <a className="text-button" href="#applications" onClick={onClose}>Back to applications</a>
      </div>
      <p className="interview-scope"><strong>{application.jobTitle} at {application.companyName}</strong></p>
      {!visible && <p className="list-message" role="status">Loading timeline…</p>}
      {visible && 'error' in visible && <p className="notice-error" role="alert">{visible.error}{' '}
        <button className="text-button" type="button" onClick={() => setRevision((value) => value + 1)}>Retry</button>
      </p>}
      {timeline?.notes && (
        <div className="timeline-original">
          <strong>Application notes</strong>
          <p>{timeline.notes}</p>
        </div>
      )}
      {timeline && (
        <form className="application-editor timeline-form" onSubmit={(event) => void handleSave(event)}>
          <label className="form-field">
            <span>New note</span>
            <textarea required maxLength={5000} rows={3} value={note} disabled={saving}
              onChange={(event) => setNote(event.target.value)} />
          </label>
          <button className="add-button" type="submit" disabled={saving || !note.trim()}>{saving ? 'Saving…' : 'Add note'}</button>
        </form>
      )}
      {saveError && <p className="notice-error" role="alert">{saveError}</p>}
      {message && <p className="form-success" role="status">{message}</p>}
      {timeline && (timeline.entries.length === 0
        ? <p className="list-message">No timeline entries yet.</p>
        : <ol className="interview-list timeline-list">
          {timeline.entries.map((entry) => (
            <li key={entry.id}>
              <div className="interview-details">
                <time dateTime={entry.recordedAt}>{dateFormatter.format(new Date(entry.recordedAt))}</time>
                {entry.note === null
                  ? <strong>{entry.previousStatus === null
                    ? `Added as ${entry.newStatus}`
                    : `Status changed from ${entry.previousStatus} to ${entry.newStatus}`}</strong>
                  : <p>{entry.note}</p>}
              </div>
            </li>
          ))}
        </ol>)}
    </>
  )
}
