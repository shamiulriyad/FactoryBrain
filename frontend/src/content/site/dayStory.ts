/**
 * "One day in the factory" (/one-day): a single working day told in scenes, with
 * every system role in it. The factory, people and numbers are invented; each
 * step is something the product does, and who may do it follows AccessCatalog.cs.
 *
 * The numbers belong together, so change them together:
 *  - 800 shirts left at 08:00, hourly output 98, 100, 62, 84, 104, then 104, 103,
 *    105, so 40 are left at 17:00 (hourly target 100, lunch 13:00–14:00);
 *  - 12,000 shirts at 24 a carton = 500 cartons;
 *  - fabric: 1,000 kg delivered at 08:40, 960 accepted, billed as 1,000 at 16:20;
 *  - final inspection: lot of 12,000, level II, AQL 2.5 = sample 315, limit 14.
 */

export type Lang = "en" | "bn";
export type Text = Record<Lang, string>;

/** The system roles, by the names used in ROLE_GROUPS (facts.ts), with their Bangla names. */
export const ROLE_BN = {
  "Super Admin": "সুপার অ্যাডমিন",
  "Factory Admin": "ফ্যাক্টরি অ্যাডমিন",
  "Factory Manager": "ফ্যাক্টরি ম্যানেজার",
  "Management Viewer": "মালিক / পরিচালক",
  "Production Supervisor": "প্রোডাকশন সুপারভাইজার",
  "IE / Planning Officer": "আইই / প্ল্যানিং অফিসার",
  "Monitoring Operator": "মনিটরিং অপারেটর",
  "Maintenance Officer": "মেইনটেন্যান্স অফিসার",
  "QC / QA Officer": "কিউসি / কিউএ অফিসার",
  "Compliance Officer": "কমপ্লায়েন্স অফিসার",
  "Merchandiser": "মার্চেন্ডাইজার",
  "Commercial / Shipping Officer": "কমার্শিয়াল / শিপিং অফিসার",
  "Procurement / Purchase Officer": "ক্রয় কর্মকর্তা",
  "Accounts / Finance Officer": "হিসাব কর্মকর্তা",
  "Store / Inventory Officer": "স্টোর অফিসার",
  "Security / Gate Officer": "সিকিউরিটি / গেট অফিসার",
  "Document Controller": "ডকুমেন্ট কন্ট্রোলার",
  "HR / Attendance Officer": "এইচআর / হাজিরা অফিসার",
  "IT / Device Administrator": "আইটি / ডিভাইস অ্যাডমিন",
  "Worker": "কর্মী",
  "Medical Admin": "মেডিকেল অ্যাডমিন",
  "Doctor": "ডাক্তার",
  "Nurse": "নার্স",
} as const;

export type RoleName = keyof typeof ROLE_BN;

/** The places drawn in the building (components/story/FactoryCutaway.tsx). */
export type PlaceId = "gate" | "packing" | "store" | "medical" | "sewing" | "qc" | "orders" | "papers" | "monitoring" | "manager" | "home";

export const PLACES: Record<PlaceId, Text> = {
  gate: { en: "Gate", bn: "গেট" },
  packing: { en: "Packing", bn: "প্যাকিং" },
  store: { en: "Store", bn: "স্টোর" },
  medical: { en: "Medical", bn: "মেডিকেল" },
  sewing: { en: "Sewing Line 3", bn: "সেলাই লাইন ৩" },
  qc: { en: "Quality", bn: "কোয়ালিটি" },
  orders: { en: "Orders & shipping", bn: "অর্ডার ও শিপিং" },
  papers: { en: "Accounts & documents", bn: "হিসাব ও ডকুমেন্ট" },
  monitoring: { en: "Monitoring room", bn: "মনিটরিং রুম" },
  manager: { en: "Planning & manager", bn: "প্ল্যানিং ও ম্যানেজার" },
  home: { en: "At home", bn: "বাড়িতে" },
};

export interface Beat {
  /** Who acts: a role, or the system itself. */
  who: RoleName | "BunonBrain";
  text: Text;
  /** A person makes the call here. */
  decides?: boolean;
}

export interface Scene {
  id: string;
  /** 24-hour factory time. */
  time: string;
  place: PlaceId;
  /** Other places taking part. */
  also?: PlaceId[];
  /** Shirts still to sew, at the last hourly count. */
  left: number;
  title: Text;
  story: Text;
  beats: Beat[];
}

export const SCENES: Scene[] = [
  {
    id: "gate-opens",
    time: "07:00",
    place: "gate",
    also: ["monitoring"],
    left: 800,
    title: { en: "The gate opens", bn: "গেট খুলল" },
    story: {
      en: "Everyone in the factory knows today's number: 800. That many polo shirts are left to sew from an order of 12,000, and the truck leaves tonight.",
      bn: "আজকের সংখ্যাটা কারখানার সবাই জানে: ৮০০। ১২,০০০ পোলো শার্টের অর্ডারে এতগুলোই সেলাই বাকি, আর ট্রাক ছাড়বে আজ রাতেই।",
    },
    beats: [
      {
        who: "Security / Gate Officer",
        text: {
          en: "Opens today's gate log and visitor register. Whatever comes in or goes out will be written there.",
          bn: "আজকের গেট লগ আর ভিজিটর রেজিস্টার খোলেন। যা ঢুকবে বা বেরোবে, সব এখানে লেখা থাকবে।",
        },
      },
      {
        who: "BunonBrain",
        text: {
          en: "Shows which cameras, card readers and machine sensors are working. One camera on the sewing floor has gone quiet.",
          bn: "কোন ক্যামেরা, কার্ড রিডার আর মেশিন সেন্সর চালু আছে দেখায়। সেলাই ফ্লোরের একটা ক্যামেরা থেকে সাড়া আসছে না।",
        },
      },
      {
        who: "IT / Device Administrator",
        text: {
          en: "Sees it on the device page and gets the camera back before the shift starts.",
          bn: "ডিভাইস পেজে সেটা দেখে শিফট শুরুর আগেই ক্যামেরাটা ঠিক করেন।",
        },
      },
    ],
  },
  {
    id: "card-tap",
    time: "07:45",
    place: "gate",
    also: ["papers"],
    left: 800,
    title: { en: "Rina taps her card", bn: "রিনা কার্ড ছোঁয়ালেন" },
    story: {
      en: "Rina sews collars on Line 3. She holds her card to the reader at the gate and her attendance is recorded. Nobody has to write her name in a book.",
      bn: "রিনা লাইন ৩-এ কলার সেলাই করেন। গেটের রিডারে কার্ড ছোঁয়াতেই তাঁর হাজিরা উঠে গেল। কাউকে খাতায় নাম লিখতে হলো না।",
    },
    beats: [
      {
        who: "Worker",
        text: {
          en: "Rina opens her own page: her shift, her machine, her attendance. She sees her own records and nobody else's.",
          bn: "রিনা নিজের পেজ খোলেন: তাঁর শিফট, তাঁর মেশিন, তাঁর হাজিরা। শুধু নিজের তথ্যই দেখেন, অন্য কারও নয়।",
        },
      },
      {
        who: "HR / Attendance Officer",
        text: {
          en: "Sees who is in, who is late and who is missing. One Line 3 operator is on approved leave, so the system doesn't count them absent.",
          bn: "কে এসেছেন, কে দেরিতে, কে আসেননি, সব দেখেন। লাইন ৩-এর একজন অনুমোদিত ছুটিতে, তাই সিস্টেম তাঁকে অনুপস্থিত ধরে না।",
        },
      },
    ],
  },
  {
    id: "the-plan",
    time: "08:00",
    place: "manager",
    also: ["sewing"],
    left: 800,
    title: { en: "Everyone starts from the same plan", bn: "সবার হাতে একই প্ল্যান" },
    story: {
      en: "The machines start. Line 3 has to sew 100 shirts an hour for eight hours.",
      bn: "মেশিন চালু হলো। লাইন ৩-কে আট ঘণ্টা ধরে ঘণ্টায় ১০০ শার্ট সেলাই করতে হবে।",
    },
    beats: [
      {
        who: "IE / Planning Officer",
        text: {
          en: "Prepared this plan last night, from the shirt's sewing time, the number of operators and how fast the line really is.",
          bn: "গত রাতেই প্ল্যানটা বানিয়েছেন: শার্ট সেলাইয়ের সময়, অপারেটর কতজন আর লাইনের আসল গতি হিসাব করে।",
        },
      },
      {
        who: "Factory Manager",
        decides: true,
        text: {
          en: "Farhana checked it, approved it and published it. The person who makes a plan can't approve it.",
          bn: "ফারহানা দেখে অনুমোদন দিয়ে প্রকাশ করেছেন। যিনি প্ল্যান বানান, তিনি নিজে অনুমোদন দিতে পারেন না।",
        },
      },
      {
        who: "Production Supervisor",
        text: {
          en: "Selim opens the plan for Line 3 and puts a free operator on the empty machine.",
          bn: "সেলিম লাইন ৩-এর প্ল্যান খুলে খালি মেশিনে একজন অপারেটর বসান।",
        },
      },
    ],
  },
  {
    id: "fabric-arrives",
    time: "08:40",
    place: "store",
    also: ["gate"],
    left: 800,
    title: { en: "A truck brings fabric", bn: "কাপড়ের ট্রাক এল" },
    story: {
      en: "While Line 3 sews, the store is already busy with the next order. A supplier delivers 1,000 kg of fabric, and 40 kg of it is damaged.",
      bn: "লাইন ৩ সেলাই করছে, আর স্টোর ব্যস্ত পরের অর্ডার নিয়ে। সাপ্লায়ার ১,০০০ কেজি কাপড় এনেছে, তার ৪০ কেজি নষ্ট।",
    },
    beats: [
      {
        who: "Store / Inventory Officer",
        text: {
          en: "Writes the goods received note: 960 kg accepted, 40 kg rejected.",
          bn: "মাল গ্রহণের রসিদ (GRN) লেখেন: ৯৬০ কেজি গৃহীত, ৪০ কেজি বাতিল।",
        },
      },
      {
        who: "BunonBrain",
        text: {
          en: "Adds 960 kg to stock once the manager approves the note. The missing 40 kg will matter again this afternoon.",
          bn: "ম্যানেজার রসিদ অনুমোদন করলে স্টকে ৯৬০ কেজি যোগ করে। বাকি ৪০ কেজির কথা বিকেলে আবার আসবে।",
        },
      },
      {
        who: "Procurement / Purchase Officer",
        text: {
          en: "Sees that the purchase order is still 40 kg short and calls the supplier.",
          bn: "দেখেন ক্রয় আদেশে এখনও ৪০ কেজি কম, তাই সাপ্লায়ারকে ফোন করেন।",
        },
      },
    ],
  },
  {
    id: "next-order",
    time: "09:15",
    place: "orders",
    left: 702,
    title: { en: "The next order comes in", bn: "নতুন অর্ডার এল" },
    story: {
      en: "An email arrives from a buyer. Attached are a purchase order and a tech pack, the file that describes how the garment is made.",
      bn: "বায়ারের ইমেইল এসেছে। সঙ্গে পারচেজ অর্ডার আর টেক প্যাক, মানে পোশাকটা কীভাবে বানাতে হবে তার ফাইল।",
    },
    beats: [
      {
        who: "BunonBrain",
        text: {
          en: "Reads both files and shows each value with the sentence it came from. They disagree: the order says 10,000 pieces, the tech pack says 12,000.",
          bn: "দুটো ফাইলই পড়ে, আর প্রতিটা তথ্য কোন লাইন থেকে নেওয়া তা দেখায়। দুটোয় মিল নেই: অর্ডারে ১০,০০০ পিস, টেক প্যাকে ১২,০০০।",
        },
      },
      {
        who: "Merchandiser",
        decides: true,
        text: {
          en: "Asks the buyer which number is right, before any fabric is cut.",
          bn: "কাপড় কাটার আগেই বায়ারকে জিজ্ঞেস করেন কোন সংখ্যাটা ঠিক।",
        },
      },
    ],
  },
  {
    id: "machine-shakes",
    time: "10:20",
    place: "sewing",
    also: ["monitoring", "manager"],
    left: 602,
    title: { en: "Rina's machine starts to shake", bn: "রিনার মেশিন কাঁপতে শুরু করল" },
    story: {
      en: "Collars stop moving down the line. Every minute now costs shirts.",
      bn: "লাইনে কলার আসা বন্ধ। এখন প্রতিটা মিনিট মানে কয়েকটা শার্ট কম।",
    },
    beats: [
      {
        who: "BunonBrain",
        text: {
          en: "The sensor on the machine passes its vibration limit and raises an alert. About a minute later the maintenance agent has found what to check in the machine's own manual, with the page number.",
          bn: "মেশিনের সেন্সরে কম্পন সীমা ছাড়াতেই অ্যালার্ট ওঠে। মিনিটখানেকের মধ্যে মেইনটেন্যান্স এজেন্ট মেশিনের ম্যানুয়াল থেকে কী কী দেখতে হবে বের করে, পৃষ্ঠা নম্বরসহ।",
        },
      },
      {
        who: "Monitoring Operator",
        text: {
          en: "Sees the alert in the monitoring room, takes charge of it and passes it on.",
          bn: "মনিটরিং রুমে অ্যালার্ট দেখে দায়িত্ব নেন আর ঠিক জায়গায় জানিয়ে দেন।",
        },
      },
      {
        who: "Factory Manager",
        decides: true,
        text: {
          en: "Reads the advice and approves it. A draft repair record opens by itself.",
          bn: "পরামর্শটা পড়ে অনুমোদন দেন। মেরামতের একটা খসড়া রেকর্ড নিজে থেকেই খুলে যায়।",
        },
      },
      {
        who: "Maintenance Officer",
        text: {
          en: "Fixes the machine and completes the record: a loose needle bar, 21 minutes lost.",
          bn: "মেশিন ঠিক করে রেকর্ড পূরণ করেন: সুইয়ের বার ঢিলা ছিল, ২১ মিনিট নষ্ট।",
        },
      },
    ],
  },
  {
    id: "someone-dizzy",
    time: "11:30",
    place: "medical",
    also: ["sewing"],
    left: 540,
    title: { en: "Someone feels dizzy", bn: "একজনের মাথা ঘুরছে" },
    story: {
      en: "Shirin, two seats from Rina, has to hold on to the table.",
      bn: "রিনার দুই সিট পরে বসেন শিরিন। হঠাৎ তাঁকে টেবিল ধরে দাঁড়াতে হলো।",
    },
    beats: [
      {
        who: "Production Supervisor",
        text: {
          en: "Selim reports an emergency from his screen and the medical team sees it at once. He can't open Shirin's medical record.",
          bn: "সেলিম স্ক্রিন থেকেই জরুরি খবর দেন, মেডিকেল টিম সঙ্গে সঙ্গে দেখে। শিরিনের চিকিৎসার তথ্য তিনি খুলতে পারেন না।",
        },
      },
      {
        who: "Nurse",
        text: {
          en: "Goes to her, gives first aid and records her blood pressure.",
          bn: "কাছে গিয়ে প্রাথমিক চিকিৎসা দেন, রক্তচাপ মেপে লিখে রাখেন।",
        },
      },
      {
        who: "Doctor",
        decides: true,
        text: {
          en: "Examines her, prescribes oral saline and asks her to rest at the medical centre. The system never makes a diagnosis.",
          bn: "পরীক্ষা করে খাওয়ার স্যালাইন দেন আর মেডিকেল সেন্টারে বিশ্রাম নিতে বলেন। রোগ নির্ণয় সিস্টেম কখনো করে না।",
        },
      },
      {
        who: "Medical Admin",
        text: {
          en: "Checks the medicine stock and has someone look at the heat at that end of the floor.",
          bn: "ওষুধের স্টক দেখেন, আর ফ্লোরের ওই দিকে গরম কেন বেশি তা খোঁজ নিতে বলেন।",
        },
      },
    ],
  },
  {
    id: "behind-plan",
    time: "12:05",
    place: "sewing",
    also: ["manager"],
    left: 456,
    title: { en: "56 shirts behind", bn: "৫৬ শার্ট পিছিয়ে" },
    story: {
      en: "By noon the line should have sewn 400 shirts. It has sewn 344. With a paper board, this comes out in the evening. Selim sees it before lunch.",
      bn: "দুপুরের মধ্যে ৪০০ শার্ট হওয়ার কথা। হয়েছে ৩৪৪। কাগজের বোর্ডে এটা ধরা পড়ে সন্ধ্যায়। সেলিম দেখলেন দুপুরের খাবারের আগেই।",
    },
    beats: [
      {
        who: "BunonBrain",
        text: {
          en: "Marks the order as at risk and names the slow step: collars. It suggests moving one skilled operator over from Line 6.",
          bn: "অর্ডারটা ঝুঁকিতে বলে জানায়, আর কোন ধাপ ধীর তাও বলে: কলার। লাইন ৬ থেকে একজন দক্ষ অপারেটর আনার পরামর্শ দেয়।",
        },
      },
      {
        who: "Production Supervisor",
        text: {
          en: "Asks for overtime after 17:00, in case the line is still short.",
          bn: "লাইন তখনও পিছিয়ে থাকতে পারে ভেবে ১৭:০০-এর পর ওভারটাইম চান।",
        },
      },
      {
        who: "Factory Manager",
        decides: true,
        text: {
          en: "Approves both. Each decision is saved with her name and the time.",
          bn: "দুটোই অনুমোদন দেন। প্রতিটা সিদ্ধান্ত তাঁর নাম আর সময়সহ জমা থাকে।",
        },
      },
    ],
  },
  {
    id: "open-seam",
    time: "14:12",
    place: "qc",
    also: ["sewing"],
    left: 352,
    title: { en: "The camera finds an open seam", bn: "ক্যামেরায় ধরা পড়ল খোলা সেলাই" },
    story: {
      en: "A shirt lies on the checking table. The camera above it takes the picture by itself.",
      bn: "চেকিং টেবিলে একটা শার্ট রাখা। ওপরের ক্যামেরা নিজেই ছবি তুলল।",
    },
    beats: [
      {
        who: "BunonBrain",
        text: {
          en: "Draws a box around an open side seam and marks it as a major defect. A bell rings for the quality team and for Selim.",
          bn: "পাশের খোলা সেলাইটা বক্স করে দেখায়, বড় ত্রুটি বলে চিহ্নিত করে। কোয়ালিটি টিম আর সেলিমের কাছে ঘণ্টা বাজে।",
        },
      },
      {
        who: "QC / QA Officer",
        decides: true,
        text: {
          en: "Looks at the shirt, agrees and sends it for rework. Only defects a person has confirmed count in the quality figures.",
          bn: "শার্টটা দেখে একমত হন, ঠিক করতে পাঠান। মানুষ নিশ্চিত করলে তবেই ত্রুটি হিসাবে ওঠে।",
        },
      },
      {
        who: "Production Supervisor",
        text: {
          en: "Goes to the machine that made it and has the stitch corrected.",
          bn: "যে মেশিনে এটা হয়েছে সেখানে গিয়ে সেলাই ঠিক করান।",
        },
      },
    ],
  },
  {
    id: "safety-papers",
    time: "15:05",
    place: "papers",
    left: 248,
    title: { en: "The papers an auditor will ask for", bn: "অডিটর যে কাগজ চাইবেন" },
    story: {
      en: "Buyers want proof that a factory is safe. That proof is kept ready all year, so nobody has to hunt for it the night before an audit.",
      bn: "কারখানা নিরাপদ কি না, বায়ার তার প্রমাণ চান। সেই প্রমাণ সারা বছর তৈরি থাকে, তাই অডিটের আগের রাতে কাউকে কাগজ খুঁজতে হয় না।",
    },
    beats: [
      {
        who: "Compliance Officer",
        text: {
          en: "Files last week's fire drill: everyone out in 3 minutes, which meets the target.",
          bn: "গত সপ্তাহের ফায়ার ড্রিলের রেকর্ড জমা দেন: ৩ মিনিটে সবাই বাইরে, লক্ষ্যমাত্রার মধ্যেই।",
        },
      },
      {
        who: "BunonBrain",
        text: {
          en: "Warns that the fire licence runs out in 30 days.",
          bn: "মনে করিয়ে দেয়, ফায়ার লাইসেন্সের মেয়াদ আর ৩০ দিন।",
        },
      },
      {
        who: "Document Controller",
        text: {
          en: "Sees which of today's reports are missing, asks for them and files the approved ones.",
          bn: "আজকের কোন কোন রিপোর্ট আসেনি দেখে সেগুলো চান, আর অনুমোদিতগুলো গুছিয়ে রাখেন।",
        },
      },
    ],
  },
  {
    id: "numbers-disagree",
    time: "16:20",
    place: "orders",
    also: ["papers"],
    left: 145,
    title: { en: "Two numbers that don't match", bn: "দুটো সংখ্যা মিলছে না" },
    story: {
      en: "Tonight's shipment needs an invoice, and this morning's fabric needs paying for. Before any money moves, the papers have to agree.",
      bn: "আজ রাতের শিপমেন্টের জন্য ইনভয়েস লাগবে, আর সকালের কাপড়ের দামও দিতে হবে। টাকা দেওয়া-নেওয়ার আগে কাগজে কাগজে মিলতে হবে।",
    },
    beats: [
      {
        who: "BunonBrain",
        text: {
          en: "Compares the invoice with the buyer's order. The invoice says $4.25 a shirt, the order says $4.20.",
          bn: "বায়ারের অর্ডারের সঙ্গে ইনভয়েস মেলায়। ইনভয়েসে শার্টপ্রতি ৪.২৫ ডলার, অর্ডারে ৪.২০।",
        },
      },
      {
        who: "Commercial / Shipping Officer",
        text: {
          en: "Corrects it now, before the bank or the buyer sees it.",
          bn: "ব্যাংক বা বায়ারের চোখে পড়ার আগেই ঠিক করেন।",
        },
      },
      {
        who: "Accounts / Finance Officer",
        decides: true,
        text: {
          en: "Opens the fabric supplier's bill for 1,000 kg. The system shows that the store accepted 960 this morning, so they send the bill back.",
          bn: "কাপড়ের সাপ্লায়ারের বিল খোলেন: ১,০০০ কেজি। সিস্টেম দেখায় সকালে স্টোর নিয়েছে ৯৬০ কেজি। তাই বিল ফেরত পাঠান।",
        },
      },
    ],
  },
  {
    id: "last-shirt",
    time: "17:30",
    place: "packing",
    also: ["sewing", "qc"],
    left: 0,
    title: { en: "The last shirt", bn: "শেষ শার্ট" },
    story: {
      en: "At 17:00 Line 3 is 40 short. The overtime was approved at noon, so nobody has to run around for a signature. Half an hour later Rina sews the last collar.",
      bn: "১৭:০০-এ লাইন ৩-এর ৪০ শার্ট বাকি। ওভারটাইম দুপুরেই অনুমোদিত, তাই সইয়ের জন্য কাউকে ছুটতে হলো না। আধা ঘণ্টা পর রিনা শেষ কলারটা সেলাই করলেন।",
    },
    beats: [
      {
        who: "Worker",
        text: {
          en: "Rina can see her overtime on her own page.",
          bn: "রিনা নিজের পেজেই তাঁর ওভারটাইম দেখতে পান।",
        },
      },
      {
        who: "BunonBrain",
        text: {
          en: "Works out the final check from the inspection standard: 315 shirts out of 12,000, and no more than 14 may have a defect.",
          bn: "পরিদর্শনের আন্তর্জাতিক মান ধরে শেষ পরীক্ষার হিসাব দেয়: ১২,০০০ শার্ট থেকে ৩১৫টা দেখতে হবে, ত্রুটি থাকতে পারবে সর্বোচ্চ ১৪টায়।",
        },
      },
      {
        who: "QC / QA Officer",
        decides: true,
        text: {
          en: "Picks the shirts at random and finds 9 with a defect. The order passes.",
          bn: "এলোমেলোভাবে শার্ট তুলে দেখেন, ত্রুটি ৯টায়। অর্ডার পাস।",
        },
      },
    ],
  },
  {
    id: "gate-count",
    time: "19:00",
    place: "gate",
    also: ["packing"],
    left: 0,
    title: { en: "498, not 500", bn: "৫০০ নয়, ৪৯৮" },
    story: {
      en: "12,000 shirts make 500 cartons. The truck is loaded and its engine is running. The guard counts 498.",
      bn: "১২,০০০ শার্টে ৫০০ কার্টন। ট্রাক বোঝাই, ইঞ্জিন চালু। গার্ড গুনলেন ৪৯৮।",
    },
    beats: [
      {
        who: "Store / Inventory Officer",
        text: {
          en: "Made the gate pass for 500 cartons. The manager approved it this evening.",
          bn: "৫০০ কার্টনের গেট পাস বানিয়েছেন। সন্ধ্যায় ম্যানেজার অনুমোদন দিয়েছেন।",
        },
      },
      {
        who: "BunonBrain",
        text: {
          en: "Flags that the count at the gate and the count on the pass are different.",
          bn: "জানায়, গেটের গোনা আর পাসের সংখ্যা এক নয়।",
        },
      },
      {
        who: "Security / Gate Officer",
        decides: true,
        text: {
          en: "Holds the truck. Two cartons are still beside the packing table. They are loaded, the count is 500, and at 19:20 the truck leaves.",
          bn: "ট্রাক থামিয়ে রাখেন। দুটো কার্টন তখনও প্যাকিং টেবিলের পাশে। সেগুলো তোলা হলো, গোনা হলো ৫০০, আর ১৯:২০-এ ট্রাক ছাড়ল।",
        },
      },
    ],
  },
  {
    id: "quiet",
    time: "20:00",
    place: "home",
    also: ["manager"],
    left: 0,
    title: { en: "The factory goes quiet", bn: "কারখানা চুপচাপ" },
    story: {
      en: "The order is on the road, and tomorrow's plan is approved and waiting for Selim.",
      bn: "অর্ডার রাস্তায়। কালকের প্ল্যানও অনুমোদিত, সেলিমের জন্য তৈরি।",
    },
    beats: [
      {
        who: "Management Viewer",
        text: {
          en: "The owner looks through the day from home: output, quality, the shipment. This login can look and can't change anything.",
          bn: "মালিক বাড়ি থেকেই দিনটা দেখেন: উৎপাদন, কোয়ালিটি, শিপমেন্ট। এই লগইনে শুধু দেখা যায়, কিছু বদলানো যায় না।",
        },
      },
      {
        who: "Factory Admin",
        text: {
          en: "Creates a login for a new supervisor and checks the audit log: who approved what, and when.",
          bn: "নতুন সুপারভাইজারের লগইন বানান, আর অডিট লগ দেখেন: কে, কখন, কী অনুমোদন দিয়েছেন।",
        },
      },
      {
        who: "Super Admin",
        text: {
          en: "Looks after every company on BunonBrain. Each one's data is kept apart, and even this role can't read a worker's medical record.",
          bn: "BunonBrain-এর সব কোম্পানির দেখভাল করেন। প্রত্যেকের তথ্য আলাদা থাকে, আর কর্মীর চিকিৎসার তথ্য এই রোলও পড়তে পারে না।",
        },
      },
    ],
  },
];

/** The first scene each role appears in. */
export const FIRST_SCENE: Partial<Record<RoleName, Scene>> = SCENES.reduce<Partial<Record<RoleName, Scene>>>((acc, s) => {
  for (const b of s.beats) if (b.who !== "BunonBrain" && !acc[b.who]) acc[b.who] = s;
  return acc;
}, {});

/** How many times a person made the call. */
export const DECISIONS = SCENES.reduce((n, s) => n + s.beats.filter((b) => b.decides).length, 0);

const BN_DIGITS = "০১২৩৪৫৬৭৮৯";
/** 12000 → "12,000" or "১২,০০০"; also converts the digits of a time such as "07:45". */
export function num(value: number | string, lang: Lang): string {
  const s = typeof value === "number" ? value.toString().replace(/\B(?=(\d{3})+$)/g, ",") : value;
  return lang === "bn" ? s.replace(/\d/g, (d) => BN_DIGITS[Number(d)]) : s;
}

/** Words around the scenes. */
export const UI = {
  kicker: { en: "One day in the factory", bn: "কারখানার একটি দিন" },
  title: { en: "One order has to leave tonight.", bn: "একটা অর্ডার আজ রাতেই যেতে হবে।" },
  lead: {
    en: "Follow it from the first card tap at the gate to the truck driving out. On the way you'll meet all 23 roles in BunonBrain and see what each one does.",
    bn: "গেটে প্রথম কার্ড ছোঁয়ানো থেকে ট্রাক বেরিয়ে যাওয়া পর্যন্ত অর্ডারটার সঙ্গে থাকুন। পথে দেখা হবে BunonBrain-এর ২৩টি রোলের সঙ্গে, দেখবেন কে কী করেন।",
  },
  start: { en: "Start at 07:00", bn: "০৭:০০ থেকে শুরু করুন" },
  find: { en: "Find your job", bn: "নিজের কাজ খুঁজুন" },
  language: { en: "Story language", bn: "গল্পের ভাষা" },
  left: { en: "Shirts left to sew", bn: "সেলাই বাকি" },
  allSewn: { en: "All sewn", bn: "সেলাই শেষ" },
  prev: { en: "Previous scene", bn: "আগের দৃশ্য" },
  next: { en: "Next scene", bn: "পরের দৃশ্য" },
  decides: { en: "Decides", bn: "সিদ্ধান্ত" },
  picture: { en: "The factory building, cut open. The lit room is where the story is now.", bn: "কারখানার ভেতরের ছবি। যে ঘরে আলো, গল্প এখন সেখানে।" },
  endTitle: { en: "Same people, same machines. They just knew sooner.", bn: "একই মানুষ, একই মেশিন। শুধু খবরটা আগে জানা ছিল।" },
  endBody: {
    en: "The machine, the late line, the open seam, the wrong price and the two cartons were all found while there was still time to fix them. BunonBrain noticed. People decided.",
    bn: "মেশিনের সমস্যা, পিছিয়ে পড়া লাইন, খোলা সেলাই, ভুল দাম আর দুটো কার্টন, সবই ধরা পড়েছে ঠিক করার সময় থাকতে। চোখে পড়েছে BunonBrain-এর। সিদ্ধান্ত নিয়েছে মানুষ।",
  },
  factShirts: { en: "shirts shipped", bn: "শার্ট গেল" },
  factCartons: { en: "cartons, counted at the gate", bn: "কার্টন, গেটে গোনা" },
  factDecisions: { en: "decisions, all by people", bn: "সিদ্ধান্ত, সবই মানুষের" },
  factRoles: { en: "roles took part", bn: "রোল অংশ নিল" },
  rolesTitle: { en: "Find your job in the story", bn: "গল্পে নিজের কাজ খুঁজুন" },
  rolesLead: { en: "Pick a role to go to the moment it first appears.", bn: "যেকোনো রোলে চাপুন, গল্পে সে প্রথম যেখানে আসে সেখানে চলে যাবেন।" },
  tryTitle: { en: "Now walk through it yourself", bn: "এবার নিজে ঘুরে দেখুন" },
  tryBody: { en: "The demo factory opens without a password. Choose any of these roles and you'll see the screens that person sees.", bn: "ডেমো কারখানা খুলতে পাসওয়ার্ড লাগে না। যেকোনো রোল বেছে নিন, সেই মানুষটা যা দেখেন আপনিও তা-ই দেখবেন।" },
  tryButton: { en: "Open the demo factory", bn: "ডেমো কারখানা খুলুন" },
  note: {
    en: "The factory, the people and the numbers in this story are made up. Each step is something BunonBrain does, and machine alerts and automatic pictures need a sensor or a camera connected.",
    bn: "এই গল্পের কারখানা, মানুষ আর সংখ্যা কাল্পনিক। প্রতিটা ধাপ BunonBrain সত্যিই করে। মেশিনের অ্যালার্ট আর নিজে থেকে ছবি তোলার জন্য সেন্সর বা ক্যামেরা লাগানো থাকতে হয়।",
  },
} satisfies Record<string, Text>;

export const GROUP_BN: Record<string, string> = {
  "Administration": "প্রশাসন",
  "Management": "ব্যবস্থাপনা",
  "Production & engineering": "উৎপাদন ও ইঞ্জিনিয়ারিং",
  "Quality & compliance": "কোয়ালিটি ও কমপ্লায়েন্স",
  "Merchandising & commercial": "মার্চেন্ডাইজিং ও কমার্শিয়াল",
  "Purchasing & finance": "ক্রয় ও হিসাব",
  "Store, gate & records": "স্টোর, গেট ও রেকর্ড",
  "People & systems": "মানুষ ও সিস্টেম",
  "Medical centre & welfare": "মেডিকেল সেন্টার",
};
