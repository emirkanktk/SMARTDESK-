import { Role, Roles } from '../../core/constants/roles';
import { CHECK_IN_WORDS, EXTENSION_OPTIONS } from '../../core/models/reservation.model';
import { IconName } from '../../shared/components/icon/icon';

/** How long before its end a booking under way asks whether it needs longer (ADR-0033). */
export const ASKED_BEFORE_END_MINUTES = 10;

/** One part of the guide: what to do, step by step, and where. */
export interface GuideSection {
  id: string;
  icon: IconName;
  title: string;
  steps: readonly string[];
  /** The page where it's done. */
  link?: { path: string; label: string };
  /** Only for these roles; for everyone when absent. */
  roles?: readonly Role[];
  /** Only when the server has the assistant (ADR-0029). */
  needsAssistant?: boolean;
}

/** Everything the app does, in the order a new user needs it. */
export const GUIDE_SECTIONS: readonly GuideSection[] = [
  {
    id: 'find',
    icon: 'search',
    title: $localize`:@@guide.find.title:Find a free resource`,
    steps: [
      $localize`:@@guide.find.when:Open Availability and say when you need it, and what kind of resource.`,
      $localize`:@@guide.find.listed:Only what's free for the whole time is listed, with its capacity, features and photo.`,
      $localize`:@@guide.find.book:Book opens the booking form, already filled in.`,
    ],
    link: { path: '/availability', label: $localize`:@@guide.find.link:Find a free resource` },
  },
  {
    id: 'floor',
    icon: 'map',
    title: $localize`:@@guide.floor.title:See a floor's plan`,
    steps: [
      $localize`:@@guide.floor.colours:Floor plan shows a floor with its resources where they are: green is free, red in use, grey out of use, changing as bookings are made.`,
      $localize`:@@guide.floor.people:A place in use shows who's there in initials: yours in indigo, your team's in teal. They're all listed under the plan too; choose a place there to see it on the plan.`,
      $localize`:@@guide.floor.book:Choose one to book it from when it's free. Pick a time to see the floor as it is then.`,
      $localize`:@@guide.floor.arrange:Admins upload each floor's plan, and they and team managers put the resources in place with Arrange.`,
    ],
    link: { path: '/floor-plan', label: $localize`:@@guide.floor.link:Open the floor plan` },
  },
  {
    // ADR-0063.
    id: 'whos-in',
    icon: 'user-check',
    title: $localize`:@@guide.whosIn.title:See who's in`,
    steps: [
      $localize`:@@guide.whosIn.list:Who's in lists everyone in the office on a day, with where and when: what they booked, and the meetings they said they'd come to.`,
      $localize`:@@guide.whosIn.team:Choose My team to see just your team, and pick a day you're in together. Or look someone up by name.`,
      $localize`:@@guide.whosIn.plan:Choose a place to see it on the floor plan.`,
      $localize`:@@guide.whosIn.week:On the dashboard, Weekly occupancy shows how many people are in each day of this week or the next, your team in teal. Choose a day to see who.`,
    ],
    link: { path: '/whos-in', label: $localize`:@@guide.whosIn.link:Open Who's in` },
  },
  {
    id: 'book',
    icon: 'calendar-plus',
    title: $localize`:@@guide.book.title:Book it`,
    steps: [
      $localize`:@@guide.book.form:Check the times, add a note if you like, and choose a reminder.`,
      $localize`:@@guide.book.repeat:To repeat it, choose how often and the last day. The dates are listed first, any that aren't free with why, and booking skips those.`,
      $localize`:@@guide.book.taken:If it's taken, you're told so, with the nearest free times and what else is free then: choose one, and book again.`,
      $localize`:@@guide.book.wait:Or join the waiting list: if the time frees up, it's booked for you, and your inbox says so.`,
      // ADR-0071.
      $localize`:@@guide.book.closed:Nothing can be booked on a day the office is closed, such as a public holiday, or after it closes on an eve. The calendar, Who's in and the weekly chart say which days.`,
      $localize`:@@guide.book.favorites:Book something often? Star it on Resources: your favourites are on the dashboard, saying whether each is free, and first in the booking form.`,
      // ADR-0075.
      $localize`:@@guide.book.usualDesk:Book the same desk most days? Once you've booked one twice, Your usual desk on the dashboard shows the next days at your usual time: book one with a tap. If it's taken, the best free desk then is offered instead.`,
    ],
    link: { path: '/reservations/new', label: $localize`:@@guide.book.link:Book a resource` },
  },
  {
    id: 'door',
    icon: 'map-pin',
    title: $localize`:@@guide.door.title:Check in at the door`,
    // Read when shown: the times are the API's, and its grace is a setting (ADR-0040).
    get steps() {
      const { opensBefore, grace, warnBefore } = CHECK_IN_WORDS();
      return [
        $localize`:@@guide.door.window:Some rooms ask for a check-in: scan the QR code at the door from ${opensBefore}:before: before the start until ${grace}:after: after.`,
        $localize`:@@guide.door.released:If nobody checks in by then, the booking is released so others can use the room. Everyone on it is warned ${warnBefore}:minutes: before.`,
        $localize`:@@guide.door.screen:A room with a screen at the door shows a code that changes every 30 seconds: scan the screen itself, not a photo of it.`,
        $localize`:@@guide.door.end:Done early? End the booking from the check-in page, and the room is free again.`,
        $localize`:@@guide.door.noAccount:Not signed in on that phone? The code still opens the room's page: anyone there can check in the booking waiting for it, or report a problem.`,
        $localize`:@@guide.door.install:On your phone, add SmartDesk to the home screen: Install app in Chrome's menu, or Share, then Add to Home Screen on an iPhone. It opens like an app, and without a connection it still opens, and says so.`,
      ];
    },
  },
  {
    id: 'problem',
    icon: 'wrench',
    title: $localize`:@@guide.problem.title:Report a problem`,
    steps: [
      $localize`:@@guide.problem.where:Something wrong with a room or anything else you book? Scan the QR code at its door and press Report a problem, booked or not.`,
      $localize`:@@guide.problem.what:Say what it's about and write a few words. A photo from your phone helps, and tick it if it can't be used meanwhile.`,
      $localize`:@@guide.problem.once:The problems already reported there are listed first, and the same one isn't sent twice. Your inbox tells you when it's fixed.`,
    ],
  },
  {
    id: 'meetings',
    icon: 'team',
    title: $localize`:@@guide.meetings.title:Meetings and your inbox`,
    steps: [
      $localize`:@@guide.meetings.invite:Team managers and admins can invite people when they book; each gets a message in their inbox.`,
      $localize`:@@guide.meetings.answer:Answer from the inbox: coming, or not and why. Only the organizer sees the reason.`,
      $localize`:@@guide.meetings.news:If a meeting moves or is cancelled, everyone invited is told. A meeting that repeats is one message, answered once for all its dates.`,
    ],
    link: { path: '/inbox', label: $localize`:@@guide.meetings.link:Open your inbox` },
  },
  {
    // ADR-0069.
    id: 'visitors',
    icon: 'badge',
    title: $localize`:@@guide.visitors.title:Expecting a visitor`,
    steps: [
      $localize`:@@guide.visitors.register:Someone coming to see you? Register them under Visitors with when they're due, and send them their invitation: share its link, or let them scan its code.`,
      $localize`:@@guide.visitors.arrive:They open it on their phone, with no account, and tap I'm here at the door. You're told at once, in your inbox and on your phone.`,
      $localize`:@@guide.visitors.lobby:Ask for it, and the lobby screens welcome them for ten minutes, with their first name and yours only.`,
      $localize`:@@guide.visitors.reception:No phone to hand? Mark them arrived yourself. Admins see everyone's visitors for the day under Reception today, and can do it for you.`,
    ],
    link: { path: '/visitors', label: $localize`:@@guide.visitors.link:Open Visitors` },
  },
  {
    id: 'longer',
    icon: 'clock',
    title: $localize`:@@guide.longer.title:Running over`,
    steps: [
      $localize`:@@guide.longer.asked:${ASKED_BEFORE_END_MINUTES}:minutes: minutes before a booking ends, you're asked whether you need longer.`,
      $localize`:@@guide.longer.extend:Make it run ${EXTENSION_OPTIONS[0]}:short:, ${EXTENSION_OPTIONS[1]}:medium: or ${EXTENSION_OPTIONS[2]}:long: minutes longer with a click, as far as the room is free. My reservations has the same for a booking under way.`,
    ],
  },
  {
    id: 'mine',
    icon: 'clipboard',
    title: $localize`:@@guide.mine.title:Your reservations`,
    steps: [
      $localize`:@@guide.mine.tabs:My reservations has what's coming, what's past, what was cancelled, and the meetings you're invited to.`,
      $localize`:@@guide.mine.change:Change or cancel a booking that hasn't started. For one that repeats, cancel a single date, or that date and every later one.`,
      $localize`:@@guide.mine.calendar:Put a booking in your own calendar with Add to calendar. Or make a calendar link on your profile: your calendar app then keeps up with all of them.`,
    ],
    link: { path: '/reservations/mine', label: $localize`:@@guide.mine.link:My reservations` },
  },
  {
    id: 'team',
    icon: 'team',
    title: $localize`:@@guide.team.title:Your team`,
    steps: [
      $localize`:@@guide.team.requests:People who sign up with your email ask to join your team: approve them, or turn them down, in My team.`,
      $localize`:@@guide.team.add:Add members yourself with a temporary password; they choose their own when they first sign in.`,
      $localize`:@@guide.team.resources:A resource you add belongs to your team: only your team sees and books it.`,
    ],
    link: { path: '/team', label: $localize`:@@guide.team.link:My team` },
    roles: [Roles.Manager],
  },
  {
    id: 'problems',
    icon: 'wrench',
    title: $localize`:@@guide.problems.title:Following up problems`,
    steps: [
      $localize`:@@guide.problems.live:Problems reported at the resources you look after come in as they're made: a message pops up, and Problems in the menu counts the new ones.`,
      $localize`:@@guide.problems.resolve:Start on one, and mark it resolved once it's fixed; whoever reported it is told.`,
      $localize`:@@guide.problems.close:If it can't be used meanwhile, take it out of use until a time you choose. You see first where each booking in that time goes: to a free place like it, or cancelled when there's none. Their people are told where and why.`,
    ],
    link: { path: '/issues', label: $localize`:@@guide.problems.link:Reported problems` },
    roles: [Roles.Admin, Roles.Manager],
  },
  {
    id: 'admin',
    icon: 'sliders',
    title: $localize`:@@guide.admin.title:Running the office`,
    steps: [
      $localize`:@@guide.admin.overview:Admin shows every reservation, and the resources out of use.`,
      $localize`:@@guide.admin.blocks:Block a resource for cleaning or repairs under Blocked windows; the bookings already there move to a free place like it, or are cancelled.`,
      $localize`:@@guide.admin.closedDays:Close the whole office for a day under Booking rules: all day, or from a time on an eve. You see first which bookings it runs into; they're cancelled or cut short, and their people told why. Turkey's public holidays can be added a year at a time.`,
      $localize`:@@guide.admin.users:Approve sign-ups, change roles and disable accounts in Users; see how the resources are used in the usage report.`,
      $localize`:@@guide.admin.erase:When someone has left, disable their account, then Erase personal data: their name, email and devices go for good, their bookings still to come are cancelled, and what happened stays under "Former user".`,
      $localize`:@@guide.admin.history:Who cancelled a booking, or changed a room? History, under Admin, keeps every change: who made it, when, and what it was before.`,
      $localize`:@@guide.admin.lobby:A TV in the lobby can show the free rooms, the free desks and who's in, with nobody signed in: set it up under Lobby screens and open its link on the TV.`,
      $localize`:@@guide.admin.announcements:Tell the whole office something under Announcements: it shows at the top of everyone's dashboard and on the lobby screens until its last day, and can go to their phones too.`,
    ],
    link: { path: '/admin', label: $localize`:@@guide.admin.link:Open Admin` },
    roles: [Roles.Admin],
  },
  {
    id: 'you',
    icon: 'user',
    title: $localize`:@@guide.you.title:Make it yours`,
    steps: [
      $localize`:@@guide.you.switches:Switch between Türkçe and English, and between light and dark, at the top of the page.`,
      $localize`:@@guide.you.profile:Change your name or password from the menu under your name.`,
      $localize`:@@guide.you.notifications:Allow desktop notifications to see reminders and messages when SmartDesk isn't in front of you.`,
      $localize`:@@guide.you.notificationChoices:Choose on your profile which notifications you get - a morning summary of your day, reminders, meetings and more - and the quiet hours none comes in.`,
      $localize`:@@guide.you.myData:Download everything SmartDesk keeps about you - your account, sign-ins, bookings, messages and choices - as one file from your profile.`,
    ],
    link: { path: '/profile', label: $localize`:@@guide.you.link:My profile` },
  },
  {
    id: 'assistant',
    icon: 'sparkles',
    title: $localize`:@@guide.assistant.title:The assistant`,
    steps: [
      $localize`:@@guide.assistant.ask:Ask in your own words, like "a room for 4 on Friday afternoon".`,
      $localize`:@@guide.assistant.confirm:It suggests bookings and you confirm them: it never books by itself.`,
      $localize`:@@guide.assistant.open:Open it with the button in the corner.`,
    ],
    needsAssistant: true,
  },
];
