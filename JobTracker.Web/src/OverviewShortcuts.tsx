import { useEffect, useState } from 'react'
import { emptyFilters, getApplications, getInterviews, type Interview, type JobApplication } from './api'

const previewSize = 3
const dateFormatter = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })

type Preview<T> = { items: T[] } | { error: string }

export function OverviewShortcuts({ applicationRevision, interviewRevision, onShowPriority, onOpenApplication, onShowInterviews }: {
  applicationRevision: number
  interviewRevision: number
  onShowPriority: () => void
  onOpenApplication: (application: JobApplication) => void
  onShowInterviews: () => void
}) {
  const [priority, setPriority] = useState<Preview<JobApplication> | null>(null)
  const [upcoming, setUpcoming] = useState<Preview<Interview> | null>(null)

  useEffect(() => {
    let active = true
    getApplications(1, { ...emptyFilters, priority: 'true' }, previewSize).then((page) => {
      if (active) setPriority({ items: page.items })
    }).catch(() => {
      if (active) setPriority({ error: 'Unable to load priority applications.' })
    })
    return () => { active = false }
  }, [applicationRevision])

  useEffect(() => {
    let active = true
    getInterviews(true, undefined, previewSize).then((items) => {
      if (active) setUpcoming({ items })
    }).catch(() => {
      if (active) setUpcoming({ error: 'Unable to load upcoming interviews.' })
    })
    return () => { active = false }
  }, [interviewRevision])

  return (
    <div className="overview-shortcuts">
      <section className="overview-card" aria-labelledby="upcoming-preview-title">
        <div className="section-heading">
          <h2 id="upcoming-preview-title">Upcoming interviews</h2>
          <a className="text-button" href="#interviews" onClick={onShowInterviews}>View schedule</a>
        </div>
        {!upcoming && <p className="list-message">Loading interviews…</p>}
        {upcoming && 'error' in upcoming && <p className="list-message" role="status">{upcoming.error}</p>}
        {upcoming && 'items' in upcoming && (upcoming.items.length === 0
          ? <p className="list-message">No upcoming interviews.</p>
          : <ul>
            {upcoming.items.map((interview) => (
              <li key={interview.id}>
                <strong>{interview.jobTitle} at {interview.companyName}</strong>
                <time dateTime={interview.startsAt}>{dateFormatter.format(new Date(interview.startsAt))}</time>
              </li>
            ))}
          </ul>)}
      </section>
      <section className="overview-card" aria-labelledby="priority-preview-title">
        <div className="section-heading">
          <h2 id="priority-preview-title">Priority applications</h2>
          <a className="text-button" href="#applications" onClick={onShowPriority}>View all priority</a>
        </div>
        {!priority && <p className="list-message">Loading priority applications…</p>}
        {priority && 'error' in priority && <p className="list-message" role="status">{priority.error}</p>}
        {priority && 'items' in priority && (priority.items.length === 0
          ? <p className="list-message">No priority applications yet.</p>
          : <ul>
            {priority.items.map((application) => (
              <li key={application.id}>
                <a className="text-button" href="#applications" onClick={() => onOpenApplication(application)}>
                  {application.jobTitle} at {application.companyName}
                </a>
                <span>{application.status}</span>
              </li>
            ))}
          </ul>)}
      </section>
    </div>
  )
}
