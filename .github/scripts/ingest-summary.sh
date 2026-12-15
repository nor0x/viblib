#!/usr/bin/env bash
# Job summary for the Ingest workflow: what ran, and what it added to the database.
#
#   ingest-summary.sh snapshot <db>         KEY=value lines for $GITHUB_ENV: counts before the pipeline runs
#   ingest-summary.sh report <db> [<log>]   Markdown for $GITHUB_STEP_SUMMARY: before/after, new posts and books
#
# report reads the snapshot back from the environment, plus the run's settings (AFTER, MIN_COMMENTS,
# MAX_POSTS, TIME_LIMIT, EXTRACTOR, CONTINUE_RUN, SITE_URL) and GitHub's own variables. <log> is the
# pipeline's console output, for the extractor it picked and whether it stopped at the time limit.
set -euo pipefail

cmd=${1:?usage: ingest-summary.sh snapshot|report <db> [<log>]}
db=${2:?usage: ingest-summary.sh snapshot|report <db> [<log>]}
log=${3:-/dev/null}

q() { sqlite3 -batch -noheader "$db" "$1"; }

# Totals shown in the before/after table, as "name|sql" pairs.
totals=(
  "POSTS|select count(*) from Posts"
  "IMAGES|select count(*) from PostImages"
  "COMMENTS|select count(*) from Comments"
  "BOOKS|select count(distinct BookId) from Recommendations"
  "RECS|select count(*) from Recommendations"
  "POSTS_WITH_BOOKS|select count(distinct PostId) from Recommendations"
  "COVERS|select count(*) from Books where CoverCachedAt is not null"
  # Ids only grow, so anything above these was added by this run.
  "MAX_BOOK_ID|select coalesce(max(Id), 0) from Books"
  "MAX_REC_ID|select coalesce(max(Id), 0) from Recommendations"
)

if [ "$cmd" = snapshot ]; then
  echo "INGEST_STARTED_MS=$(date +%s%3N)"
  for t in "${totals[@]}"; do
    # No database yet (first run against an empty site): everything starts at zero.
    if [ -f "$db" ]; then echo "INGEST_BEFORE_${t%%|*}=$(q "${t#*|}")"; else echo "INGEST_BEFORE_${t%%|*}=0"; fi
  done
  exit 0
fi
[ "$cmd" = report ] || { echo "Unknown command '$cmd'" >&2; exit 1; }

since=${INGEST_STARTED_MS:-0}
max_book=${INGEST_BEFORE_MAX_BOOK_ID:-0}
max_rec=${INGEST_BEFORE_MAX_REC_ID:-0}
site=${SITE_URL:-}
site=${site%/}

# Escapes text for a Markdown table cell (SQL expression in, SQL expression out).
cell() { echo "replace(replace(replace(replace(coalesce($1, ''), '|', '\\|'), '[', '\\['), ']', '\\]'), char(10), ' ')"; }
n() { printf '%s' "$1" | sed -E ':a;s/^([0-9]+)([0-9]{3})/\1,\2/;ta'; }
delta() { local d=$(($2 - $1)); if [ "$d" -gt 0 ]; then echo "**+$(n "$d")**"; elif [ "$d" -lt 0 ]; then echo "−$(n "${d#-}")"; else echo "–"; fi; }
duration() { local s=$1; if [ "$s" -ge 3600 ]; then echo "$((s / 3600))h $((s % 3600 / 60))m"; else echo "$((s / 60))m $((s % 60))s"; fi; }

declare -A after
for t in "${totals[@]}"; do after[${t%%|*}]=$(q "${t#*|}"); done
before() { local v="INGEST_BEFORE_$1"; echo "${!v:-0}"; }

new_posts=$(q "select count(*) from Posts where IngestedAt >= $since")
new_books=$(q "select count(distinct BookId) from Recommendations where BookId > $max_book")
found_recs=$(q "select count(*) from Recommendations where Id > $max_rec")
extracted=$(q "select count(*) from Posts where ExtractedAt >= $since")
images=$(q "select count(*) from PostImages where DownloadedAt >= $since")
covers=$(q "select count(*) from Books where CoverCachedAt >= $since")
pending=$(q "select count(*) from Posts where ExtractedAt is null")
seconds=$(( ($(date +%s%3N) - since) / 1000 ))

extractor=$(grep -oP 'Extracting with \K\S+' "$log" | tail -n1 || true)
sync=$(grep -oP 'Posts: \K\d+ added, \d+ refreshed, \d+ skipped' "$log" | tail -n1 || true)

case "${GITHUB_EVENT_NAME:-}" in
  schedule) trigger="Daily schedule" ;;
  workflow_dispatch) trigger="Started by @${GITHUB_TRIGGERING_ACTOR:-${GITHUB_ACTOR:-?}}" ;;
  *) trigger=${GITHUB_EVENT_NAME:-local} ;;
esac
if [ -n "${CONTINUE_RUN:-}" ]; then
  origin="Database of run [$CONTINUE_RUN](${GITHUB_SERVER_URL:-https://github.com}/${GITHUB_REPOSITORY:-}/actions/runs/$CONTINUE_RUN) (continued)"
else
  origin="Live database"
fi
window="created since ${AFTER:-$(date -u -d '30 days ago' +%F) (last 30 days)}, ≥ ${MIN_COMMENTS:-25} comments"
[ -n "${MAX_POSTS:-}" ] && window+=", at most $(n "$MAX_POSTS") posts"
if grep -q 'Time limit reached' "$log"; then
  status="⏸️ Stopped at the ${TIME_LIMIT:-?} min time limit after $(duration "$seconds"); finished work is kept and the next run continues"
else
  status="✅ Finished all stages in $(duration "$seconds")${TIME_LIMIT:+ (limit ${TIME_LIMIT} min)}"
fi
# Arctic Shift requests that failed even after retries; their posts stay pending for the next run.
arctic_failures=$(grep -cE 'Post sync stopped early|Comments failed for post' "$log" || true)
if [ "${arctic_failures:-0}" -gt 0 ]; then
  status+="; ⚠️ $(n "$arctic_failures") Arctic Shift requests kept failing, the next run retries them"
fi

echo "## 📚 Ingest run${GITHUB_RUN_NUMBER:+ #$GITHUB_RUN_NUMBER}: $(n "$new_posts") new posts, $(n "$found_recs") recommendations, $(n "$new_books") new books"
echo
echo "| Run | |"
echo "|---|---|"
echo "| Trigger | $trigger |"
echo "| Started from | $origin |"
echo "| Posts | $window |"
echo "| Extractor | \`${extractor:-${EXTRACTOR:-auto}}\` |"
echo "| Pipeline | $status |"
echo
echo "### Database"
echo
echo "| | Before | After | Change |"
echo "|---|---:|---:|---:|"
for row in "Posts|POSTS" "Images|IMAGES" "Comments|COMMENTS" "Recommended books|BOOKS" "Recommendations|RECS" \
           "Posts with books|POSTS_WITH_BOOKS" "Cached covers|COVERS"; do
  key=${row#*|} b=$(before "${row#*|}")
  echo "| ${row%%|*} | $(n "$b") | $(n "${after[$key]}") | $(delta "$b" "${after[$key]}") |"
done
echo
echo "### This run"
echo
[ -n "$sync" ] && echo "- **Sync:** $sync (no images, removed or too few comments)"
echo "- **Images downloaded:** $(n "$images"), **covers cached:** $(n "$covers")"
echo "- **Posts extracted:** $(n "$extracted")$(q "select ' (' || group_concat(n || ' ' || w, ', ') || ')' from (select count(*) n, '\`' || coalesce(ExtractedWith, '?') || '\`' w from Posts where ExtractedAt >= $since group by ExtractedWith order by n desc)"), $(n "$pending") still waiting"
echo "- **Recommendations found:** $(n "$found_recs") (includes posts re-extracted by a better extractor), for $(n "$new_books") books not in the archive before"
# LlmUsage arrived with a later migration, but the pipeline has migrated the database by now.
q "select '- **Model calls:** ' || printf('%,d', count(*)) || ', ' || printf('%,d', coalesce(sum(InputTokens), 0)) || ' input tokens (' || printf('%,d', coalesce(sum(CachedInputTokens), 0)) || ' cached), ' || printf('%,d', coalesce(sum(OutputTokens), 0)) || ' output tokens, est. ' || printf('\$%.4f', coalesce(sum(CostUsd), 0)) || ' (all time ' || (select printf('\$%.2f', coalesce(sum(CostUsd), 0)) from LlmUsage) || ')' from LlmUsage where CreatedAt >= $since having count(*) > 0"

if [ "$new_posts" -gt 0 ]; then
  echo
  echo "### New posts"
  echo
  [ "$new_posts" -gt 15 ] && echo "The 15 highest scoring of $(n "$new_posts"):" && echo
  echo "| Post | Score | Comments | Images | Books |"
  echo "|---|---:|---:|---:|---:|"
  # Link to the post's page on the site (live once the publish job is done), or else to Reddit.
  if [ -n "$site" ]; then link="'$site/vibes/' || p.Id"; else link="p.Permalink"; fi
  q "select '| [' || $(cell p.Title) || '](' || $link || ')' || iif(p.Over18, ' 🔞', '') || ' | ' || printf('%,d', p.Score) || ' | ' || printf('%,d', p.NumComments)
       || ' | ' || (select count(*) from PostImages i where i.PostId = p.Id) || ' | ' || (select count(distinct BookId) from Recommendations r where r.PostId = p.Id) || ' |'
     from Posts p where p.IngestedAt >= $since order by p.Score desc limit 15"
fi

if [ "$found_recs" -gt 0 ]; then
  echo
  echo "### Most recommended this run"
  echo
  echo "| Book | This run | All time |"
  echo "|---|---:|---:|"
  if [ -n "$site" ]; then title="'[' || $(cell b.Title) || '](' || '$site/books/' || b.Id || ')'"; else title="'*' || $(cell b.Title) || '*'"; fi
  q "select '| ' || $title || coalesce(' by ' || $(cell b.Author), '') || iif(b.Id > $max_book, ' 🆕', '')
       || ' | ' || r.n || ' | ' || (select count(*) from Recommendations a where a.BookId = b.Id) || ' |'
     from (select BookId, count(*) n from Recommendations where Id > $max_rec group by BookId) r join Books b on b.Id = r.BookId
     order by r.n desc, b.Title limit 10"
fi
