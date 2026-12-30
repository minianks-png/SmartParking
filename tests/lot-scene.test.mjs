/* Pure path and occupancy model regression; Node.js is optional for this test. */
import assert from "node:assert/strict";
import * as sim from "../src/Server/SmartParking.LocalServer/public/js/lot-scene.js";
const slots=sim.defaultSlots().map(s=>({...s,state:"free"}));
const e={direction:"entry",success:true,slot:"A01",license_plate:"29B1-12345",vehicle_type:"Motorcycle",session_id:1};
const car={...e,slot:"B01",vehicle_type:"Car",license_plate:"30A-54321"};
function samples(ev){const m=sim.motion(ev);const frames=[];for(let t=0;t<m.duration;t+=25)frames.push(sim.frameAt(m,t));return {m,frames}}
for(const slot of sim.defaultSlots()){
    const ev={...e,slot:slot.slot,vehicle_type:slot.vehicle_type};
    const ent=samples(ev),out=samples({...ev,direction:"exit"});
    assert(ent.frames.some(f=>f.entryGate==="open"&&f.exitGate==="closed"));
    assert(out.frames.some(f=>f.exitGate==="open"&&f.entryGate==="closed"));
    const final=sim.frameAt(ent.m,ent.m.duration);
    assert(Math.abs(final.x-sim.positions[slot.slot].x-24)<.01&&Math.abs(final.y-sim.positions[slot.slot].y)<15);
    assert(ent.frames.every(f=>Number.isFinite(f.x)&&Number.isFinite(f.angle)));
}
for(const direction of ["entry","exit"]){
    const deny={...e,direction,success:false,slot:null};
    assert(samples(deny).frames.every(f=>f.entryGate!=="open"&&f.exitGate!=="open"));
    assert.equal(sim.applyEvent(slots,deny),slots);
}
const filled=sim.applyEvent(sim.applyEvent(slots,e),car);
assert.equal(filled[0].license_plate,e.license_plate);
assert.equal(filled[4].license_plate,car.license_plate);
assert.equal(sim.applyEvent(filled,{...car,direction:"exit"})[4].state,"free");
console.log("PASS all eight slot paths, gate animation, rejection barrier closed, visual slot-state transitions");
