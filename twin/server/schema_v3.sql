CREATE TABLE IF NOT EXISTS usage_records (
 job_id TEXT NOT NULL, ordinal INTEGER NOT NULL, record TEXT NOT NULL, created_at INTEGER NOT NULL,
 PRIMARY KEY(job_id,ordinal),
 FOREIGN KEY(job_id,ordinal) REFERENCES attempts(job_id,ordinal) ON DELETE CASCADE
);
