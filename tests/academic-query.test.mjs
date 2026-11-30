import assert from "node:assert/strict";
import test from "node:test";
import {
  createAcademicResult,
  getDateRange,
  isVerifiedEventAdvice,
  isVerifiedExplanation,
  sanitizeModelResponse
} from "../src/academic-query.js";

const currentDate = "2026-11-17";
const assessments = [
  { id: 1, title: "Networking Report", moduleName: "Networks", deadline: "2026-11-20", daysRemaining: 3, priority: "High", status: "In progress", targetWords: 2000, currentWords: 800, remainingWords: 1200, completionPercentage: 40, overdue: false },
  { id: 2, title: "UX Prototype", moduleName: "Design", deadline: "2026-11-20", daysRemaining: 3, priority: "Medium", status: "In progress", targetWords: 2000, currentWords: 1900, remainingWords: 100, completionPercentage: 95, overdue: false },
  { id: 3, title: "Research Proposal", moduleName: "Research", deadline: "2026-11-10", daysRemaining: -7, priority: "High", status: "In progress", targetWords: 1500, currentWords: 500, remainingWords: 1000, completionPercentage: 33, overdue: true },
  { id: 4, title: "Reflection", moduleName: "Skills", deadline: "2026-11-17", daysRemaining: 0, priority: "Low", status: "In progress", targetWords: 500, currentWords: 100, remainingWords: 400, completionPercentage: 20, overdue: false },
  { id: 5, title: "Portfolio Draft", moduleName: "Design", deadline: "2026-11-18", daysRemaining: 1, priority: "Medium", status: "In progress", targetWords: 1000, currentWords: 200, remainingWords: 800, completionPercentage: 20, overdue: false },
  { id: 6, title: "Design Plan", moduleName: "Design", deadline: "2026-11-26", daysRemaining: 9, priority: "High", status: "In progress", targetWords: 1200, currentWords: 0, remainingWords: 1200, completionPercentage: 0, overdue: false },
  { id: 7, title: "Database Review", moduleName: "Databases", deadline: "2026-12-03", daysRemaining: 16, priority: "Low", status: "In progress", targetWords: 800, currentWords: 400, remainingWords: 400, completionPercentage: 50, overdue: false },
  { id: 8, title: "Winter Essay", moduleName: "Literature", deadline: "2026-12-15", daysRemaining: 28, priority: "Medium", status: "In progress", targetWords: 3000, currentWords: 1000, remainingWords: 2000, completionPercentage: 33, overdue: false },
  { id: 9, title: "Ethics Case Study", moduleName: "Ethics", deadline: "2026-11-21", daysRemaining: 4, priority: "High", status: "Completed", targetWords: 1000, currentWords: 1000, remainingWords: 0, completionPercentage: 100, overdue: false },
  { id: 10, title: "Old Coursework", moduleName: "History", deadline: "2025-12-30", daysRemaining: -322, priority: "Low", status: "In progress", targetWords: 1000, currentWords: 0, remainingWords: 1000, completionPercentage: 0, overdue: true }
];
const events = [
  { id: 21, title: "Library workshop", startDate: "2026-11-19", category: "University event", moduleName: null }
];
const context = { currentDate, assessments, events };

function makeEvent(id, title, overrides = {}) {
  return {
    id,
    title,
    description: "",
    category: "University event",
    startAt: "2026-11-26T00:00:00",
    endAt: "2026-11-26T00:00:00",
    startDate: "2026-11-26",
    endDate: "2026-11-26",
    isAllDay: true,
    moduleName: null,
    assessmentId: null,
    relatedAssessment: null,
    ...overrides
  };
}

const teacherMeeting = makeEvent(31, "Meeting with your teacher", {
  description: "Final Project discussion meeting about the current stage of the project"
});
const eventContext = (items, overrides = {}) => ({ currentDate: "2026-11-26", assessments, events: items, ...overrides });

const evaluationQuestions = [
  { question: "What assignments do I have?", intent: "allAssignments", includes: "Networking Report" },
  { question: "List every assessment", intent: "allAssignments", includes: "Ethics Case Study" },
  { question: "Show my active assignments", intent: "activeAssignments", includes: "Research Proposal" },
  { question: "What is my next deadline?", intent: "nextDeadline", includes: "Reflection" },
  { question: "Which deadline comes up next?", intent: "nextDeadline", includes: "Reflection" },
  { question: "What is my last deadline of this year?", intent: "lastDeadlineThisYear", includes: "Winter Essay" },
  { question: "When is the latest assessment due this year?", intent: "lastDeadlineThisYear", includes: "Winter Essay" },
  { question: "What is due today?", intent: "today", includes: "Reflection" },
  { question: "Which assignments are due tomorrow?", intent: "tomorrow", includes: "Portfolio Draft" },
  { question: "What is due this week?", intent: "thisWeek", includes: "Networking Report" },
  { question: "What assignments are due next week?", intent: "nextWeek", includes: "Design Plan" },
  { question: "What is due this month?", intent: "thisMonth", includes: "Research Proposal" },
  { question: "What is due next month?", intent: "nextMonth", includes: "Database Review" },
  { question: "Do I have anything overdue?", intent: "overdue", includes: "Research Proposal" },
  { question: "Show my completed assessments", intent: "completed", includes: "Ethics Case Study" },
  { question: "How is Networking Report progressing?", intent: "progress", includes: "40%" },
  { question: "How many words remain for Networking Report?", intent: "progress", includes: "1,200 remaining" },
  { question: "What is the priority of UX Prototype?", intent: "specificAssignment", includes: "Medium priority" },
  { question: "Which assignment should I focus on first?", intent: "recommendation", includes: "Research Proposal" },
  { question: "Summarise my workload", intent: "workloadSummary", includes: "overdue" },
  { question: "Give me an overview of my work", intent: "workloadSummary", includes: "incomplete" },
  { question: "When is my Networking Report due?", intent: "specificAssignment", includes: "2026-11-20" },
  { question: "Tell me about Research Proposal", intent: "assignmentExplanation", includes: "" },
  { question: "What about the upcoming calendar event?", intent: "calendarEvents", includes: "Library workshop" },
  { question: "What's next on my calendar?", intent: "calendarEvents", includes: "Library workshop" },
  { question: "How many words do I have left for that?", intent: "followup", previous: { intent: "nextDeadline", assessmentIds: [1, 2] }, includes: "Networking Report" },
  { question: "What about the other assignment?", intent: "followup", previous: { intent: "nextDeadline", assessmentIds: [1, 2] }, includes: "UX Prototype" },
  { question: "Is there a test I don't have?", intent: "unsupported", includes: "I can help" },
  { question: "When is Unknown Assignment due?", intent: "specificAssignment", includes: "could not find" },
  { question: "Do I have any assignments due next week?", intent: "nextWeek", includes: "Design Plan" },
  { question: "What work is still in progress?", intent: "activeAssignments", includes: "Winter Essay" },
  { question: "Which assignment is closest to completion?", intent: "mostComplete", includes: "UX Prototype" },
  { question: "How many assessments are left?", intent: "workloadSummary", includes: "incomplete" },
  { question: "Show the deadline after November", intent: "unsupported", includes: "I can help" },
  { question: "How many words are left for a deleted assignment?", intent: "specificAssignment", includes: "could not find" }
  ,
  { question: "Can you tell me the difference between you and ChatGPT?", intent: "conversational", includes: "" },
  { question: "What is my Test 2 about? Can you give me a small example?", intent: "assignmentExplanation", includes: "could not find" },
  { question: "Can you write a whole assignment?", intent: "writingAssistance", includes: "" },
  { question: "How can I organise my studies better?", intent: "conversational", includes: "" },
  { question: "Hello!", intent: "greeting", includes: "Hello" }
];

test("date range calculation uses local calendar week and month boundaries", () => {
  assert.deepEqual(getDateRange("thisWeek", currentDate), ["2026-11-16", "2026-11-22"]);
  assert.deepEqual(getDateRange("nextWeek", currentDate), ["2026-11-23", "2026-11-29"]);
  assert.deepEqual(getDateRange("thisMonth", currentDate), ["2026-11-01", "2026-11-30"]);
  assert.deepEqual(getDateRange("nextMonth", currentDate), ["2026-12-01", "2026-12-31"]);
  assert.deepEqual(getDateRange("thisYear", currentDate), ["2026-01-01", "2026-12-31"]);
});

for (const evaluation of evaluationQuestions) {
  test(`query evaluation: ${evaluation.question}`, () => {
    const result = createAcademicResult(evaluation.question, context, evaluation.previous ?? null);
    assert.equal(result.intent, evaluation.intent);
    assert.match(result.response, new RegExp(evaluation.includes.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"), "i"));
  });
}

test("next and last deadlines include ties and ignore completed or out-of-year items", () => {
  const noEarlierDeadline = { ...context, assessments: assessments.filter(item => item.id !== 4 && item.id !== 5) };
  const next = createAcademicResult("What is my next deadline?", noEarlierDeadline);
  assert.deepEqual(next.assessments.map(item => item.id), [1, 2]);
  const last = createAcademicResult("What is my last deadline this year?", context);
  assert.deepEqual(last.assessments.map(item => item.id), [8]);
  const thisWeek = createAcademicResult("What is due this week?", context);
  assert.equal(thisWeek.assessments.some(item => item.status === "Completed"), false);
});

test("follow-up assessment IDs are resolved against fresh data", () => {
  const freshContext = { ...context, assessments: assessments.filter(item => item.id !== 1) };
  const result = createAcademicResult(
    "How many words do I have left for that?",
    freshContext,
    { intent: "nextDeadline", assessmentIds: [1, 2] }
  );
  assert.deepEqual(result.assessments.map(item => item.id), []);
  assert.match(result.response, /could not match/i);
});

test("empty assessment data produces explicit responses instead of invented records", () => {
  const empty = { currentDate, assessments: [], events: [] };
  assert.match(createAcademicResult("What assignments do I have?", empty).response, /no assessments/i);
  assert.match(createAcademicResult("What is my next deadline?", empty).response, /no upcoming/i);
  assert.match(createAcademicResult("Do I have overdue work?", empty).response, /no overdue/i);
});

test("word progress is not presented as submission status", () => {
  const result = createAcademicResult("How is UX Prototype progressing?", context);
  assert.match(result.response, /95% by word count/i);
  assert.doesNotMatch(result.response, /submitted/i);
});

test("model explanations with verified facts pass validation", () => {
  const result = createAcademicResult("When is Networking Report due?", context);
  assert.equal(isVerifiedExplanation("Networking Report is due November 20, 2026 in 3 days.", result), true);
});

test("unverified model dates, counts, named assignments, and HTML are rejected", () => {
  const result = createAcademicResult("When is Networking Report due?", context);
  assert.equal(isVerifiedExplanation("It is due November 21, 2026.", result), false);
  assert.equal(isVerifiedExplanation("You have 5 days remaining.", result), false);
  assert.equal(isVerifiedExplanation("The assessment called Test 2 is due soon.", result), false);
  assert.equal(isVerifiedExplanation("<strong>Due soon</strong>", result), false);
});

test("assessment topic questions explain when the brief is not stored", () => {
  const result = createAcademicResult("Tell me about Research Proposal", context);
  assert.equal(result.intent, "assignmentExplanation");
  assert.deepEqual(result.assessments.map(item => item.id), [3]);
  assert.match(result.response, /brief and topic are not stored/i);
});

test("model output strips assistant wrappers and withholds prompt metadata or placeholders", () => {
  assert.equal(sanitizeModelResponse("<|assistant|>A concise answer.<|im_end|>"), "A concise answer.");
  assert.equal(sanitizeModelResponse(
    "<|im_start|>assistant\nThe event is in the library.<|im_end|>"
  ), "The event is in the library.");
  assert.equal(sanitizeModelResponse("Current verified application context: {}"), "");
  assert.equal(sanitizeModelResponse("User question: What is due?\nRespond directly to the user's question."), "");
  assert.equal(sanitizeModelResponse("The topic is [ASSIGNMENT_TOPIC]."), "");
  assert.equal(sanitizeModelResponse("<strong>Answer</strong>"), "");
});

test("model recommendations are withheld for non-recommendation questions", () => {
  const result = createAcademicResult("What is my last deadline this year?", context);
  assert.equal(isVerifiedExplanation("Focus on the task with the highest remaining words first.", result), false);
  assert.equal(isVerifiedExplanation("Recommendation: Review Test 1 before its due date.", result), false);
});

test("meeting details use the current event description and preserve all-day status", () => {
  const result = createAcademicResult(
    "My meeting with the teacher, what is that about?",
    eventContext([teacherMeeting])
  );
  assert.equal(result.intent, "calendarEventLookup");
  assert.match(result.response, /You have a meeting with your teacher on 26 November 2026/i);
  assert.match(result.response, /description says: "Final Project discussion meeting about the current stage of the project"/i);
  assert.match(result.response, /marked all-day, so a specific meeting time isn't listed/i);
  assert.doesNotMatch(result.response, /climate|agricultural/i);
  assert.deepEqual(result.events.map(event => event.id), [31]);
  assert.equal(result.context.events[0].description, teacherMeeting.description);
});

test("multi-word Calendar meeting titles route to verified event details", () => {
  const meeting = makeEvent(41, "MVP Verification Meeting", {
    description: "Review final project evaluation and submission checklist.",
    startAt: "2026-12-16T10:00:00",
    endAt: "2026-12-16T11:00:00",
    startDate: "2026-12-16",
    endDate: "2026-12-16",
    isAllDay: false
  });
  const result = createAcademicResult(
    "What is my MVP Verification Meeting about?",
    eventContext([meeting])
  );
  assert.equal(result.intent, "calendarEventLookup");
  assert.deepEqual(result.events.map(event => event.id), [41]);
  assert.match(result.response, /Review final project evaluation and submission checklist/i);
});

test("meeting without a description is explicit and does not invent an agenda", () => {
  const result = createAcademicResult(
    "What's my meeting about?",
    eventContext([makeEvent(32, "Meeting with teacher")])
  );
  assert.match(result.response, /does not include a description/i);
  assert.doesNotMatch(result.response, /agenda|climate|project discussion/i);
});

test("an unmatched meeting request returns no fabricated event details", () => {
  const result = createAcademicResult(
    "When is my meeting with the teacher?",
    eventContext([])
  );
  assert.match(result.response, /couldn't find a matching event/i);
  assert.deepEqual(result.events, []);
  assert.doesNotMatch(result.response, /climate|teacher.*26 November/i);
});

test("similar matching meetings are returned for disambiguation", () => {
  const similar = [
    makeEvent(33, "Project meeting with advisor"),
    makeEvent(34, "Project meeting with supervisor", { startAt: "2026-11-27T00:00:00", startDate: "2026-11-27" })
  ];
  const result = createAcademicResult("Tell me about my project meeting", eventContext(similar));
  assert.match(result.response, /found 2 matching Calendar events/i);
  assert.deepEqual(result.events.map(event => event.id), [33, 34]);
});

test("event date ranges and category queries use current Calendar records", () => {
  const tomorrow = makeEvent(39, "Design workshop", {
    category: "Study session",
    startAt: "2026-11-27T09:00:00",
    endAt: "2026-11-27T10:00:00",
    startDate: "2026-11-27",
    endDate: "2026-11-27",
    isAllDay: false
  });
  const nextDayUniversity = makeEvent(40, "University lecture", {
    category: "University event",
    startAt: "2026-11-28T00:00:00",
    endAt: "2026-11-28T00:00:00",
    startDate: "2026-11-28",
    endDate: "2026-11-28"
  });
  const records = [tomorrow, nextDayUniversity];
  assert.deepEqual(
    createAcademicResult("Do I have any events tomorrow?", eventContext(records)).events.map(event => event.id),
    [39]
  );
  assert.deepEqual(
    createAcademicResult("Do I have any university events?", eventContext(records)).events.map(event => event.id),
    [40]
  );
  assert.deepEqual(
    createAcademicResult("When does my next class start?", eventContext(records)).events.map(event => event.id),
    [39]
  );
});

test("an event without a specific time never receives an invented start time", () => {
  const untimed = makeEvent(35, "Teacher meeting", {
    startAt: "2026-11-27",
    endAt: "2026-11-27",
    startDate: "2026-11-27",
    endDate: "2026-11-27",
    isAllDay: false
  });
  const result = createAcademicResult("When is my teacher meeting?", eventContext([untimed]));
  assert.match(result.response, /does not list a specific start time/i);
  assert.doesNotMatch(result.response, /\b\d{2}:\d{2}\b/);
});

test("timed events retain their actual start and end times", () => {
  const timed = makeEvent(36, "Teacher meeting", {
    startAt: "2026-11-27T09:30:00",
    endAt: "2026-11-27T10:30:00",
    startDate: "2026-11-27",
    endDate: "2026-11-27",
    isAllDay: false
  });
  const result = createAcademicResult("When is my teacher meeting?", eventContext([timed]));
  assert.match(result.response, /scheduled from 09:30 to 10:30/i);
});

test("follow-ups resolve event IDs against fresh data and identify deleted events", () => {
  const result = createAcademicResult(
    "What should I prepare for it?",
    eventContext([]),
    { intent: "calendarEventLookup", eventIds: [31] }
  );
  assert.equal(result.intent, "calendarEventAdvice");
  assert.deepEqual(result.events, []);
  assert.match(result.response, /may have been deleted or changed/i);

  const neverFound = createAcademicResult(
    "What should I prepare for it?",
    eventContext([]),
    { intent: "calendarEventLookup", eventIds: [] }
  );
  assert.match(neverFound.response, /couldn't find a matching event/i);
  assert.deepEqual(neverFound.context.events, []);
});

test("new events are immediately available to fresh calendar lookups", () => {
  const newlyCreated = makeEvent(37, "New lab meeting", { description: "Discuss the lab project" });
  const result = createAcademicResult(
    "When is my new lab meeting?",
    eventContext([newlyCreated])
  );
  assert.deepEqual(result.referencedEventIds, [37]);
  assert.match(result.response, /New lab meeting on 26 November 2026/i);
});

test("edited event descriptions replace stale conversation data", () => {
  const edited = { ...teacherMeeting, description: "Review the updated project prototype" };
  const result = createAcademicResult(
    "What is my meeting about?",
    eventContext([edited]),
    { intent: "calendarEventLookup", eventIds: [31] }
  );
  assert.match(result.response, /updated project prototype/i);
  assert.doesNotMatch(result.response, /current stage of the project/i);
});

test("assignment deadline questions remain in the assessment factual path", () => {
  const result = createAcademicResult("When is my Networking Report due?", context);
  assert.equal(result.intent, "specificAssignment");
  assert.match(result.response, /2026-11-20/);
});

test("general academic questions do not retrieve or expose calendar records", () => {
  const result = createAcademicResult("What is ethical hacking?", eventContext([teacherMeeting]));
  assert.equal(result.intent, "conversational");
  assert.deepEqual(result.events, []);
  assert.deepEqual(result.context.events, []);
});

test("calendar and assessment questions show only actual linked assessment data", () => {
  const linkedEvent = makeEvent(38, "Project meeting", {
    description: "Review project progress",
    assessmentId: 1,
    relatedAssessment: { id: 1, title: "Networking Report", moduleName: "Networks", deadline: "2026-11-20" }
  });
  const result = createAcademicResult(
    "Tell me about my project meeting and its linked assessment",
    eventContext([linkedEvent])
  );
  assert.equal(result.intent, "calendarHybrid");
  assert.deepEqual(result.assessments.map(item => item.id), [1]);
  assert.match(result.response, /Networking Report/);

  const unlinked = createAcademicResult(
    "Tell me about my project meeting and its linked assessment",
    eventContext([teacherMeeting])
  );
  assert.match(unlinked.response, /no linked assessment in Antler/i);
  assert.deepEqual(unlinked.assessments, []);
});

test("event preparation follow-ups are advice, not asserted calendar facts", () => {
  const result = createAcademicResult(
    "What should I prepare for it?",
    eventContext([teacherMeeting]),
    { intent: "calendarEventLookup", eventIds: [31] }
  );
  assert.equal(result.intent, "calendarEventAdvice");
  assert.deepEqual(result.referencedEventIds, [31]);
  assert.equal(isVerifiedEventAdvice(
    "You could prepare a brief project demonstration, a concise progress summary, technical challenges, and questions for your teacher.",
    result
  ), true);
  assert.equal(isVerifiedEventAdvice(
    "You should prepare slides about climate change and agricultural practices for the meeting.",
    result
  ), false);
  assert.equal(isVerifiedEventAdvice(
    "The meeting will take place at 10:00 and cover climate change.",
    result
  ), false);
});
