const DAY_MS = 86_400_000;

function parseLocalDate(value) {
  const [year, month, day] = value.split("-").map(Number);
  return new Date(year, month - 1, day, 12);
}

function formatLocalDate(date) {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
}

function addDays(date, count) {
  const result = new Date(date);
  result.setDate(result.getDate() + count);
  return result;
}

function daysBetween(start, end) {
  return Math.round((parseLocalDate(end) - parseLocalDate(start)) / DAY_MS);
}

function getDateRange(intent, currentDate) {
  const today = parseLocalDate(currentDate);
  const dayOfWeek = (today.getDay() + 6) % 7;
  const monday = addDays(today, -dayOfWeek);
  switch (intent) {
    case "today":
      return [currentDate, currentDate];
    case "tomorrow": {
      const tomorrow = formatLocalDate(addDays(today, 1));
      return [tomorrow, tomorrow];
    }
    case "thisWeek":
      return [formatLocalDate(monday), formatLocalDate(addDays(monday, 6))];
    case "nextWeek": {
      const nextMonday = addDays(monday, 7);
      return [formatLocalDate(nextMonday), formatLocalDate(addDays(nextMonday, 6))];
    }
    case "thisMonth":
      return [
        `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, "0")}-01`,
        formatLocalDate(new Date(today.getFullYear(), today.getMonth() + 1, 0, 12))
      ];
    case "nextMonth": {
      const nextMonth = new Date(today.getFullYear(), today.getMonth() + 1, 1, 12);
      return [
        formatLocalDate(nextMonth),
        formatLocalDate(new Date(nextMonth.getFullYear(), nextMonth.getMonth() + 1, 0, 12))
      ];
    }
    case "thisYear":
      return [`${today.getFullYear()}-01-01`, `${today.getFullYear()}-12-31`];
    default:
      return null;
  }
}

function normalizeQuestion(question) {
  return question.toLocaleLowerCase().replace(/[’']/g, "").replace(/\s+/g, " ").trim();
}

function identifyAssessment(question, assessments) {
  const normalized = normalizeQuestion(question);
  return assessments
    .map(item => ({ item, title: normalizeQuestion(item.title) }))
    .filter(candidate => candidate.title && normalized.includes(candidate.title))
    .sort((a, b) => b.title.length - a.title.length)[0]?.item ?? null;
}

function rankAssessments(items) {
  const priorities = { High: 0, Medium: 1, Low: 2 };
  return [...items].sort((a, b) =>
    Number(b.overdue) - Number(a.overdue) ||
    (a.overdue
      ? (priorities[a.priority] ?? 3) - (priorities[b.priority] ?? 3) || a.daysRemaining - b.daysRemaining
      : a.daysRemaining - b.daysRemaining || (priorities[a.priority] ?? 3) - (priorities[b.priority] ?? 3)) ||
    a.deadline.localeCompare(b.deadline) ||
    a.id - b.id
  );
}

function eventDate(event) {
  return event.startDate ?? event.startAt?.slice(0, 10) ?? "";
}

function eventSearchText(event) {
  return normalizeQuestion([
    event.title, event.description, event.category, event.moduleName,
    event.relatedAssessment?.title, event.relatedAssessment?.moduleName
  ].filter(Boolean).join(" "));
}

function matchingEvents(question, events) {
  const ignored = new Set([
    "about", "any", "are", "does", "happening", "have", "help", "is", "it", "my", "of", "on",
    "the", "that", "this", "to", "what", "whats", "when", "with", "write", "written", "did",
    "tell", "description", "please", "your"
  ]);
  const tokens = [...new Set(normalizeQuestion(question).match(/[a-z0-9]+/g) ?? [])]
    .filter(token => token.length > 2 && !ignored.has(token));
  if (/\buniversity\b/.test(normalizeQuestion(question))) {
    const universityEvents = events.filter(event => normalizeQuestion(event.category ?? "").includes("university"));
    if (universityEvents.length) return universityEvents;
  }
  if (!tokens.length) return [];

  const scored = events.map(event => {
    const titleTokens = new Set(normalizeQuestion(event.title ?? "").match(/[a-z0-9]+/g) ?? []);
    const searchableTokens = new Set(eventSearchText(event).match(/[a-z0-9]+/g) ?? []);
    const matched = tokens.filter(token => searchableTokens.has(token));
    const titleMatches = tokens.filter(token => titleTokens.has(token)).length;
    return { event, score: matched.length + titleMatches };
  }).filter(item => item.score > 0);
  if (!scored.length) return [];
  const highestScore = Math.max(...scored.map(item => item.score));
  return scored.filter(item => item.score === highestScore)
    .map(item => item.event)
    .sort((a, b) => eventDate(a).localeCompare(eventDate(b)) || a.id - b.id);
}

function resolveCalendarIntent(question, previous, events, assessments) {
  const text = normalizeQuestion(question);
  const mentionsCalendar = /\b(calendar|events?|schedule|meetings?|classes?)\b/.test(text)
    || /\b(?:my|the|our|your|next|teacher|project)\s+(?:\w+\s+)?(?:meetings?|class(?:es)?)\b|\bmeetings?\s+with\b|\b(?:when|about|description|details)\b.*\bmeeting\b/.test(text)
    || /\bwhat(?:s| is) happening\b/.test(text);
  const eventFollowup = previous?.intent?.startsWith("calendar") &&
    /\b(it|that|those|them|prepare|preparation|approach|bring|discuss|question|example|other)\b/.test(text);
  if (!mentionsCalendar && !eventFollowup) return null;

  const rangeMatch = /\b(tomorrow|today|this week|next week|this month|next month|upcoming|next event|next meeting|next class|next on (?:my|the) calendar|any (?:university )?events?)\b/.test(text);
  const asksSpecificEvent = /\b(description|describe|details|when|what did i write|teacher|project)\b/.test(text)
    || /\babout\b/.test(text) && /\b(meetings?|class(?:es)?)\b/.test(text);
  const hybrid = /\b(assignment|assessment|deadline|due date)\b/.test(text);

  if (eventFollowup && !mentionsCalendar) {
    return {
      intent: !previous.eventIds?.length
        ? "calendarEventUnresolvedFollowup"
        : /\b(prepare|preparation|approach|bring|discuss|questions?)\b/.test(text)
          ? "calendarEventAdvice" : "calendarEventFollowup",
      events: previous.eventIds
        .map(id => events.find(event => event.id === id))
        .filter(Boolean)
    };
  }
  if (rangeMatch) {
    const rangeIntent = /\btomorrow\b/.test(text) ? "tomorrow"
      : /\btoday\b/.test(text) ? "today"
        : /\bnext week\b/.test(text) ? "nextWeek"
          : /\bthis week\b/.test(text) ? "thisWeek"
            : /\bnext month\b/.test(text) ? "nextMonth"
              : /\bthis month\b/.test(text) ? "thisMonth" : "upcoming";
    const isNextEventQuery = /\b(next event|next meeting|next class|next on (?:my|the) calendar)\b/.test(text);
    const intent = hybrid ? "calendarHybrid" : asksSpecificEvent && !isNextEventQuery
      ? "calendarEventLookup" : "calendarEvents";
    return {
      intent, rangeIntent,
      events: intent === "calendarEventLookup" ? matchingEvents(question, events) : []
    };
  }

  const matches = matchingEvents(question, events);
  return {
    intent: hybrid ? "calendarHybrid" : "calendarEventLookup",
    events: matches
  };
}

function resolveIntent(question, previous = null, assessments = [], events = []) {
  const text = normalizeQuestion(question);
  if (/^(?:hi|hello|hey|good morning|good afternoon|good evening)(?: there| antler)?[!.?,\s]*$/.test(text))
    return { intent: "greeting" };
  const followup = /\b(that|it|those|them|the other|other one|what about|and for)\b/.test(text);
  const conversational =
    /\b(difference|different from|chatgpt|ethical hacking|organise|organize|plan|technique|study better|approach|structure|example|explain|simpler|writing assistance|write (a |the |whole )?assignment|whole assignment)\b/.test(text);

  const calendarIntent = resolveCalendarIntent(question, previous, events, assessments);
  if (calendarIntent) return calendarIntent;
  if (followup && previous?.intent) {
    return { intent: "followup", followup: true };
  }

  if ((/\b(calendar event|events|event)\b/.test(text) || /\bcalendar\b/.test(text)) &&
      /\b(upcoming|next|this week|tomorrow|today|calendar)\b/.test(text))
    return { intent: "calendarEvents" };
  if (/\b(last|latest)\b.*\b(deadline|due)\b.*\b(this year|year)\b/.test(text) ||
      /\b(last|latest)\b.*\b(deadline|due)\b/.test(text) && /\b(year|annual)\b/.test(text))
    return { intent: "lastDeadlineThisYear" };
  if (!/\bnext week|next month\b/.test(text) &&
      (/\b(next|upcoming|nearest|closest)\b.*\b(deadline|due)\b/.test(text) ||
       /\b(deadline|due)\b.*\b(next|upcoming)\b/.test(text)))
    return { intent: "nextDeadline" };
  if (/\boverdue|past due|late\b/.test(text))
    return { intent: "overdue" };
  if (/\bcompleted|finished|submitted\b/.test(text))
    return { intent: "completed" };
  if (/\b(assignments?|assessments?)\b/.test(text) && /\b(all|every|list|what do i have|what assignments do i have)\b/.test(text))
    return { intent: "allAssignments" };
  if (/\b(active|in progress|remaining|unfinished|not completed)\b/.test(text) &&
      /\b(assignments?|assessments?|work|coursework)\b/.test(text))
    return { intent: "activeAssignments" };
  if (/\b(today|due today)\b/.test(text))
    return { intent: "today" };
  if (/\btomorrow\b/.test(text))
    return { intent: "tomorrow" };
  if (/\bnext week\b/.test(text))
    return { intent: "nextWeek" };
  if (/\bthis week\b/.test(text))
    return { intent: "thisWeek" };
  if (/\bnext month\b/.test(text))
    return { intent: "nextMonth" };
  if (/\bthis month\b/.test(text))
    return { intent: "thisMonth" };
  if (/\b(workload|summary|overview|how many assignments|how many assessments)\b/.test(text))
    return { intent: "workloadSummary" };
  if (/\b(closest|most complete|highest progress)\b/.test(text) && /\b(completion|complete|progress)\b/.test(text))
    return { intent: "mostComplete" };
  if (/\b(word|words)\b/.test(text) && /\b(next|upcoming)\b/.test(text))
    return { intent: "progressNextDeadline" };
  if (/\b(focus|priorit|which.*first|what.*first|recommend)\b/.test(text))
    return { intent: "recommendation" };

  const match = identifyAssessment(text, assessments);
  if (match) {
    if (conversational || /\b(about|explain|example|approach|structure|topic)\b/.test(text))
      return { intent: "assignmentExplanation", assessmentId: match.id };
    return { intent: /\bword|words|progress|completion\b/.test(text) ? "progress" : "specificAssignment", assessmentId: match.id };
  }
  if (/\b(word|words|progress|completion)\b/.test(text) && /\b(for|about|on)\b/.test(text))
    return { intent: "specificAssignment" };
  if (/\b(when|what date|what day)\b/.test(text) && /\b(due|deadline)\b/.test(text))
    return { intent: "specificAssignment" };
  if (/\bword|words|progress|completion\b/.test(text))
    return { intent: "progress" };
  if (/\b(priority|priorities)\b/.test(text))
    return { intent: "priorities" };
  if (/\b(assignment|assessment|coursework|test)\b/.test(text) &&
      /\b(about|example|explain|topic|approach|structure)\b/.test(text))
    return { intent: "assignmentExplanation" };
  if (/\b(assignment|assessment|coursework)\b/.test(text) && /\b(write|writing|whole|essay|help me|can you)\b/.test(text))
    return { intent: "writingAssistance" };
  if (/\b(explain|tell me|what is|what are|how should|how can|give me|help me|difference|ethical hacking|technique|organise|organize|study)\b/.test(text))
    return { intent: "conversational" };
  if (/\bassignment|assessment|coursework\b/.test(text))
    return { intent: "assignmentExplanation" };
  return { intent: "unsupported" };
}

function getReferencedItems(intent, question, previous, context) {
  const all = context.assessments;
  const active = all.filter(item => item.status !== "Completed");
  const range = getDateRange(intent, context.currentDate);
  const query = normalizeQuestion(question);

  switch (intent) {
    case "allAssignments":
    case "workloadSummary":
      return all;
    case "activeAssignments":
      return rankAssessments(active);
    case "nextDeadline":
      {
        const upcoming = active.filter(item => item.daysRemaining >= 0)
          .sort((a, b) => a.deadline.localeCompare(b.deadline) || a.id - b.id);
        return upcoming.length ? upcoming.filter(item => item.deadline === upcoming[0].deadline) : [];
      }
    case "progressNextDeadline": {
      const upcoming = active.filter(item => item.daysRemaining >= 0)
        .sort((a, b) => a.deadline.localeCompare(b.deadline) || a.id - b.id);
      return upcoming.length ? upcoming.filter(item => item.deadline === upcoming[0].deadline) : [];
    }
    case "lastDeadlineThisYear": {
      const [from, to] = getDateRange("thisYear", context.currentDate);
      const yearItems = active.filter(item => item.deadline >= from && item.deadline <= to)
        .sort((a, b) => b.deadline.localeCompare(a.deadline) || a.id - b.id)
        ;
      return yearItems.length ? yearItems.filter(item => item.deadline === yearItems[0].deadline) : [];
    }
    case "today":
    case "tomorrow":
    case "thisWeek":
    case "nextWeek":
    case "thisMonth":
    case "nextMonth":
      return active.filter(item => item.deadline >= range[0] && item.deadline <= range[1])
        .sort((a, b) => a.deadline.localeCompare(b.deadline) || a.id - b.id);
    case "overdue":
      return rankAssessments(active.filter(item => item.overdue));
    case "completed":
      return rankAssessments(all.filter(item => item.status === "Completed"));
    case "recommendation":
      return rankAssessments(active).slice(0, 1);
    case "mostComplete":
      return [...active].sort((a, b) => b.completionPercentage - a.completionPercentage || a.daysRemaining - b.daysRemaining).slice(0, 1);
    case "progress":
    case "priorities":
    case "specificAssignment":
    case "assignmentExplanation": {
      const found = identifyAssessment(question, all);
      if (found) return [found];
      if (intent === "progress" || intent === "priorities") return rankAssessments(active);
      return [];
    }
    case "followup": {
      let referenced = (previous?.assessmentIds ?? [])
        .map(id => all.find(item => item.id === id))
        .filter(Boolean);
      if (/\bother\b/.test(query) && previous?.assessmentIds?.length) {
        const priorId = previous.assessmentIds[0];
        referenced = referenced.filter(item => item.id !== priorId).slice(0, 1);
      } else if (/\b(that|it)\b/.test(query)) {
        const priorId = previous?.assessmentIds?.[0];
        const matched = all.find(item => item.id === priorId);
        referenced = matched ? [matched] : [];
      }
      if (/\bword|words|progress|completion\b/.test(query)) return referenced;
      if (/\bdeadline|due|when\b/.test(query)) return referenced;
      return referenced;
    }
    case "assignmentExplanation":
    case "writingAssistance":
    case "conversational":
      return [];
    default:
      return [];
  }
}

function getRecommendation(item) {
  if (!item) return null;
  const reason = item.overdue
    ? `It is overdue and marked ${item.priority} priority.`
    : `It is due ${item.deadline} (${item.daysRemaining} days remaining) and marked ${item.priority} priority.`;
  const nextStep = item.remainingWords > 0
    ? `Work on a focused section toward the remaining ${item.remainingWords.toLocaleString()} words.`
    : "Review the assessment and confirm its submission status; word-count progress alone does not mean it was submitted.";
  return { reason, nextStep };
}

function summarize(intent, items, all, context, question) {
  const fmt = item => `${item.title} (${item.deadline}, ${item.daysRemaining < 0 ? `${Math.abs(item.daysRemaining)} days overdue` : item.daysRemaining === 0 ? "due today" : `${item.daysRemaining} days remaining`}, ${item.priority} priority)`;
  if (intent === "greeting")
    return "Hello! I can answer questions using your saved assessment and Calendar records, or help with general academic explanations and study advice.";
  if (intent === "nextDeadline")
    return items.length ? `Your next incomplete assessment deadline is ${fmt(items[0])}.` : "You have no upcoming incomplete assessment deadlines.";
  if (intent === "lastDeadlineThisYear")
    return items.length ? `Your last incomplete assessment deadline this calendar year is ${fmt(items[0])}.` : `You have no incomplete assessment deadlines remaining in ${context.currentDate.slice(0, 4)}.`;
  if (["today", "tomorrow", "thisWeek", "nextWeek", "thisMonth", "nextMonth"].includes(intent))
    return items.length ? `${items.length} incomplete assessment${items.length === 1 ? "" : "s"} match that date range: ${items.map(fmt).join("; ")}.` : "No incomplete assessments are due in that date range.";
  if (intent === "overdue")
    return items.length ? `Overdue assessments: ${items.map(fmt).join("; ")}.` : "You have no overdue incomplete assessments.";
  if (intent === "completed")
    return items.length ? `Completed assessments: ${items.map(item => item.title).join("; ")}. Completion is based on the saved status, not word count.` : "There are no assessments marked completed.";
  if (intent === "recommendation") {
    if (!items.length) return "You have no incomplete assessments to prioritise.";
    const item = items[0];
    return `Prioritise ${item.title}. ${getRecommendation(item).reason} ${getRecommendation(item).nextStep}`;
  }
  if (intent === "mostComplete") {
    if (!items.length) return "There are no incomplete assessments with word-count progress to compare.";
    const item = items[0];
    return `${item.title} is closest to completion at ${item.completionPercentage}% by word count (${item.remainingWords.toLocaleString()} words remaining).`;
  }
  if (intent === "progressNextDeadline")
    return items.length
      ? items.map(item => `${item.title}: ${item.currentWords.toLocaleString()} of ${item.targetWords.toLocaleString()} words, ${item.remainingWords.toLocaleString()} remaining (${item.completionPercentage}% by word count).`).join("\n")
      : "There are no upcoming incomplete assessments with word-count information.";
  if (intent === "progress" || intent === "priorities" || intent === "specificAssignment") {
    if (!items.length) return intent === "specificAssignment"
      ? "I could not find a matching assessment. Check the title or ask for the full assessment list."
      : "I could not identify a matching assessment. Try including its title.";
    return items.map(item =>
      `${item.title} (${item.moduleName}): ${item.currentWords.toLocaleString()} of ${item.targetWords.toLocaleString()} words; ${item.remainingWords.toLocaleString()} remaining (${item.completionPercentage}% by word count); ${item.status}; deadline ${item.deadline}; ${item.priority} priority.`
    ).join("\n");
  }
  if (intent === "workloadSummary" || intent === "allAssignments" || intent === "activeAssignments") {
    const overdue = all.filter(item => item.overdue);
    const active = all.filter(item => item.status !== "Completed");
    const dueSoon = active.filter(item => item.daysRemaining >= 0 && item.daysRemaining <= 7);
    if (!items.length) return intent === "allAssignments" || intent === "workloadSummary"
      ? "You have no assessments in Antler."
      : "You have no incomplete assessments.";
    const lead = intent === "workloadSummary"
      ? `${all.length} assessment${all.length === 1 ? "" : "s"} total; ${active.length} incomplete, ${all.length - active.length} completed, ${overdue.length} overdue, and ${dueSoon.length} due in the next seven days. `
      : "";
    return lead + items.map(fmt).join("; ") + ".";
  }
  if (intent === "calendarEvents") {
    const events = (context.events ?? []).filter(event => event.startDate >= context.currentDate)
      .sort((a, b) => a.startDate.localeCompare(b.startDate)).slice(0, 8);
    return events.length
      ? `Upcoming calendar events: ${events.map(event => `${event.title} (${event.startDate}, ${event.category})`).join("; ")}.`
      : "There are no upcoming calendar events.";
  }
  if (intent === "followup") {
    if (!items.length) return "I could not match that follow-up to a current assessment. Please mention its title.";
    if (/\bword|words|progress|completion\b/.test(normalizeQuestion(question)))
      return items.map(item => `${item.title} has ${item.remainingWords.toLocaleString()} words remaining (${item.currentWords.toLocaleString()} of ${item.targetWords.toLocaleString()}, ${item.completionPercentage}% by word count).`).join("\n");
    return items.map(fmt).join("; ");
  }
  if (intent === "assignmentExplanation") {
    if (!items.length)
      return "I could not find a matching assessment, so I cannot verify its topic or requirements. Check the assessment title or share its brief for help.";
    const item = items[0];
    return `Antler records ${item.title} for ${item.moduleName}, due ${item.deadline}, with a ${item.targetWords.toLocaleString()}-word target. The assessment brief and topic are not stored in Antler, so I cannot verify what it is about.`;
  }
  if (intent === "writingAssistance" || intent === "conversational")
    return "";
  return "I can help with assignment lists, deadlines, date ranges, overdue or completed work, progress, priorities, and workload summaries.";
}

function formatEventDate(value) {
  const [year, month, day] = value.split("-").map(Number);
  return new Intl.DateTimeFormat("en-GB", {
    day: "numeric", month: "long", year: "numeric", timeZone: "UTC"
  }).format(new Date(Date.UTC(year, month - 1, day)));
}

function formatEventTime(value) {
  const match = value?.match(/T(\d{2}):(\d{2})/);
  return match ? `${match[1]}:${match[2]}` : null;
}

function formatEventDetails(event) {
  const date = formatEventDate(eventDate(event));
  const title = event.title ? `${event.title[0].toLocaleLowerCase()}${event.title.slice(1)}` : "event";
  const titleWithArticle = /^(?:a|an|the)\b/i.test(title) ? title : `a ${title}`;
  const parts = [`You have ${titleWithArticle} on ${date}.`];
  if (event.description?.trim()) {
    const description = event.description.trim().replace(/[.!?]+$/, "");
    parts.push(`According to your Calendar, the description says: "${description}".`);
  } else {
    parts.push("Your Calendar does not include a description for this event.");
  }
  if (event.isAllDay) {
    parts.push("The event is marked all-day, so a specific meeting time isn't listed.");
  } else {
    const startTime = formatEventTime(event.startAt);
    const endTime = formatEventTime(event.endAt);
    if (startTime && endTime) parts.push(`It is scheduled from ${startTime} to ${endTime}.`);
    else if (startTime) parts.push(`It starts at ${startTime}; no end time is listed.`);
    else parts.push("Your Calendar does not list a specific start time.");
  }
  return parts.join(" ");
}

function getCalendarEvents(intent, rangeIntent, currentDate, events, question) {
  let matches = events;
  if (/\buniversity\b/i.test(question))
    matches = matches.filter(event => normalizeQuestion(event.category ?? "").includes("university"));
  if (rangeIntent === "upcoming") {
    matches = matches.filter(event => eventDate(event) >= currentDate);
  } else if (rangeIntent) {
    const [from, to] = getDateRange(rangeIntent, currentDate);
    matches = matches.filter(event => eventDate(event) >= from && eventDate(event) <= to);
  }
  matches = [...matches].sort((a, b) =>
    (a.startAt ?? eventDate(a)).localeCompare(b.startAt ?? eventDate(b)) || a.id - b.id
  );
  if (/\b(next event|next meeting|next class|next on (?:my|the) calendar)\b/.test(normalizeQuestion(question))) {
    const first = matches[0];
    matches = first ? matches.filter(event => eventDate(event) === eventDate(first)) : [];
  }
  return matches;
}

function summarizeCalendar(intent, events, assessments, rangeIntent) {
  if (!events.length) {
    if (intent === "calendarEventUnresolvedFollowup")
      return "I couldn't find a matching event in your current Calendar, so I can't give event-specific advice.";
    if (intent === "calendarEventFollowup" || intent === "calendarEventAdvice")
      return "I can't find that event in your current Calendar. It may have been deleted or changed.";
    if (intent === "calendarEvents" || intent === "calendarHybrid")
      return "I couldn't find any matching Calendar events in the selected date range.";
    return "I couldn't find a matching event in your current Calendar.";
  }
  if (events.length > 1 && ["calendarEventLookup", "calendarEventFollowup", "calendarEventAdvice"].includes(intent))
    return `I found ${events.length} matching Calendar events. Which one do you mean?`;
  if (intent === "calendarEvents" || intent === "calendarHybrid" && rangeIntent) {
    const eventSummary = `Your Calendar has ${events.length} matching event${events.length === 1 ? "" : "s"}: ${events.map(event => `${event.title} (${formatEventDate(eventDate(event))}${event.isAllDay ? ", all-day" : formatEventTime(event.startAt) ? `, ${formatEventTime(event.startAt)}` : ", no start time listed"})`).join("; ")}.`;
    if (intent !== "calendarHybrid") return eventSummary;
    const linked = events.map(event => event.relatedAssessment).filter(Boolean);
    const uniqueLinked = [...new Map(linked.map(item => [item.id, item])).values()];
    if (!uniqueLinked.length) return `${eventSummary} No assessment is linked to these events in Antler.`;
    return `${eventSummary} Linked assessment${uniqueLinked.length === 1 ? "" : "s"}: ${uniqueLinked.map(item => `${item.title} (${item.moduleName}, deadline ${item.deadline})`).join("; ")}.`;
  }
  const details = formatEventDetails(events[0]);
  if (intent === "calendarEventAdvice") return details;
  if (intent === "calendarHybrid") {
    const linked = events[0].relatedAssessment;
    return `${details}${linked ? ` The linked assessment is ${linked.title} (${linked.moduleName}), due ${linked.deadline}.` : " This event has no linked assessment in Antler."}`;
  }
  return details;
}

function createAcademicResult(question, context, previous = null) {
  const identified = resolveIntent(question, previous, context.assessments, context.events ?? []);
  const intent = identified.intent;
  if (intent.startsWith("calendar")) {
    const allEvents = context.events ?? [];
    let events = identified.events ?? [];
    if (intent === "calendarEvents" || intent === "calendarHybrid" || intent === "calendarEventLookup" && identified.rangeIntent) {
      const selectedEvents = intent === "calendarEventLookup" ? events : allEvents;
      events = getCalendarEvents(intent, identified.rangeIntent ?? "upcoming", context.currentDate, selectedEvents, question);
      if (intent === "calendarHybrid" && !identified.rangeIntent)
        events = matchingEvents(question, allEvents);
    }
    const linkedAssessments = [...new Map(events.map(event => event.relatedAssessment).filter(Boolean)
      .map(item => [item.id, context.assessments.find(assessment => assessment.id === item.id) ?? item])).values()];
    const response = summarizeCalendar(intent, events, linkedAssessments, identified.rangeIntent);
    return {
      intent,
      response,
      assessments: linkedAssessments,
      events,
      recommendation: null,
      referencedIds: linkedAssessments.map(item => item.id).slice(0, 4),
      referencedEventIds: events.map(event => event.id).slice(0, 4),
      context: {
        currentDate: context.currentDate,
        intent,
        events: events.map(event => ({
          id: event.id,
          title: event.title,
          description: event.description ?? "",
          category: event.category,
          startAt: event.startAt ?? event.startDate,
          endAt: event.endAt ?? event.endDate,
          startDate: eventDate(event),
          endDate: event.endDate ?? eventDate(event),
          isAllDay: Boolean(event.isAllDay),
          moduleName: event.moduleName ?? null,
          assessmentId: event.assessmentId ?? null,
          relatedAssessment: event.relatedAssessment ?? null
        })),
        assessments: linkedAssessments,
        recommendation: null
      }
    };
  }
  const items = getReferencedItems(intent, question, previous, context);
  const response = summarize(intent, items, context.assessments, context, question);
  const historyIds = items.map(item => item.id).slice(0, 4);
  const relevantEvents = intent === "calendarEvents"
    ? (context.events ?? []).filter(event => event.startDate >= context.currentDate)
      .sort((a, b) => a.startDate.localeCompare(b.startDate)).slice(0, 8)
    : [];
  return {
    intent,
    response,
    assessments: items,
    events: relevantEvents,
    recommendation: intent === "recommendation" ? getRecommendation(items[0]) : null,
    referencedIds: historyIds,
    context: {
      currentDate: context.currentDate,
      intent,
      events: relevantEvents,
      assessments: items.map(({ id, title, moduleName, deadline, daysRemaining, priority, status, currentWords, targetWords, remainingWords, completionPercentage, overdue, description }) =>
        ({ id, title, moduleName, deadline, daysRemaining, priority, status, currentWords, targetWords, remainingWords, completionPercentage, overdue, description: description ?? null })),
      recommendation: intent === "recommendation" ? getRecommendation(items[0]) : null
    }
  };
}

function isVerifiedExplanation(text, result) {
  if (!text || /https?:|<[^>]*>/.test(text)) return false;
  if (!["recommendation", "mostComplete"].includes(result.context.intent) &&
      /\b(highest|lowest|more than|less than|prioritise|prioritize|focus on|start with|should work on|best next|recommendation:|recommend(?:ed|ing)?|review|consider|work on first)\b/i.test(text))
    return false;
  const items = result.context.assessments;
  const allowedNumbers = new Set();
  for (const item of items) {
    for (const value of [
      item.daysRemaining, item.currentWords, item.targetWords, item.remainingWords,
      item.completionPercentage, ...item.deadline.split("-").map(Number)
    ]) {
      allowedNumbers.add(String(Math.abs(value)));
    }
    for (const match of item.title.matchAll(/\d[\d,]*/g)) allowedNumbers.add(match[0].replaceAll(",", ""));
  }
  const verifiedDates = new Set(items.map(item => item.deadline));
  let dateSafe = true;
  const monthIndexes = { jan: 1, feb: 2, mar: 3, apr: 4, may: 5, jun: 6, jul: 7, aug: 8, sep: 9, oct: 10, nov: 11, dec: 12 };
  const datePattern = /\b(jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|jun(?:e)?|jul(?:y)?|aug(?:ust)?|sep(?:tember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\s+(\d{1,2})(?:st|nd|rd|th)?(?:,?\s+(\d{4}))?\b/gi;
  const withoutDates = text.replace(/\b\d{4}-\d{2}-\d{2}\b/g, value => {
    if (!verifiedDates.has(value)) dateSafe = false;
    return " ";
  }).replace(datePattern, (value, month, day, year) => {
    const isoDate = `${year ?? result.context.currentDate.slice(0, 4)}-${String(monthIndexes[month.toLowerCase().slice(0, 3)]).padStart(2, "0")}-${String(Number(day)).padStart(2, "0")}`;
    if (!verifiedDates.has(isoDate)) dateSafe = false;
    return " ";
  });
  if (/\b(january|february|march|april|may|june|july|august|september|october|november|december)\b/i.test(withoutDates))
    dateSafe = false;
  if (!dateSafe) return false;
  const numberTokens = withoutDates.match(/\b\d[\d,]*(?:\.\d+)?\b/g) ?? [];
  if (!numberTokens.every(token => allowedNumbers.has(token.replaceAll(",", "")))) return false;
  const namedRecords = text.matchAll(/\b(?:assignment|assessment)\s+(?:called|named)\s+["“]?([^,.;"”\n]+)/gi);
  return [...namedRecords].every(([, name]) => {
    const claimedTitle = name.replace(/[“”"]/g, "").replace(/\s+(?:is|was|will|has)\b.*$/i, "").trim();
    return items.some(item => normalizeQuestion(item.title) === normalizeQuestion(claimedTitle));
  });
}

function sanitizeModelResponse(value) {
  if (typeof value !== "string") return "";
  let text = value.trim();
  const assistantMarkers = [...text.matchAll(/<\|im_start\|>\s*assistant(?:\s+(?:analysis|final|commentary))?\s*|<\|assistant\|>/gi)];
  if (assistantMarkers.length) text = text.slice(assistantMarkers.at(-1).index + assistantMarkers.at(-1)[0].length);
  text = text.replace(/(?:<\|(?:im_end|fim_suffix|endoftext|eos|eot_id)\|>|<\/s>)+\s*$/gi, "").trim();
  if (!text || /<\|[^>]*\|>|<\/?[a-z][^>]*>/i.test(text)
    || /\b(?:current verified application context|recent conversation references|user question|system instructions|internal metadata|respond directly to the user|offer only general preparation ideas)\s*:?/i.test(text)
    || /(?:^|\n)\s*(?:system|developer|user|assistant|analysis|reasoning)\s*:/i.test(text)
    || /\[(?:[A-Z][A-Z _-]{2,}|INSERT[^\]]*)\]|\{\{[^}]+\}\}/i.test(text))
    return "";
  return text;
}

function isVerifiedEventAdvice(text, result) {
  if (!text || !result.context.events?.length || /https?:|<[^>]*>|\d/.test(text)) return false;
  if (/\b(?:event|meeting|calendar|teacher)\s+(?:is|will|includes|covers|focuses|starts|begins|ends|takes place|is scheduled)\b/i.test(text))
    return false;
  if (!/\b(?:could|consider|prepare|bring|write|review|think about|make|list|note|ask|share|show|organise|organize)\b/i.test(text))
    return false;

  const commonWords = new Set([
    "a", "about", "after", "also", "and", "are", "as", "at", "be", "briefly", "by", "can", "could",
    "clear", "current", "important", "key", "main", "relevant", "short", "specific",
    "for", "from", "helpful", "if", "in", "into", "it", "its", "keep", "list", "make", "of", "on",
    "or", "perhaps", "please", "some", "the", "then", "there", "these", "this", "those", "to", "use",
    "useful", "want", "what", "with", "you", "your"
  ]);
  const suggestionWords = new Set([
    "agenda", "ask", "brief", "bring", "challenge", "challenges", "checklist", "concise", "consider", "could",
    "demonstrate", "demonstration", "demo", "describe", "discuss", "discussion", "document", "documents",
    "draft", "evidence", "example", "examples", "goal", "goals", "have", "ideas", "issues", "make",
    "meeting", "next", "note", "notes", "outline", "plan", "prepare", "preparation", "progress",
    "project", "question", "questions", "review", "share", "show", "stage", "step", "steps", "summary",
    "technical", "teacher", "update", "work", "write"
  ]);
  const eventWords = new Set(result.context.events.flatMap(event =>
    normalizeQuestion(`${event.title} ${event.category} ${event.moduleName ?? ""}`)
      .match(/[a-z0-9]+/g) ?? []
  ));
  const words = normalizeQuestion(text).match(/[a-z0-9]+/g) ?? [];
  return words.every(word => commonWords.has(word) || suggestionWords.has(word) || eventWords.has(word));
}

export {
  createAcademicResult,
  getDateRange,
  identifyAssessment,
  isVerifiedEventAdvice,
  isVerifiedExplanation,
  normalizeQuestion,
  sanitizeModelResponse,
  resolveIntent
};
