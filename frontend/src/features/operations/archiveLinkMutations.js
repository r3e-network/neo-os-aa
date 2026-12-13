export function isArchiveLinkMutation(mutation) {
  return mutation === 'rotateCollaboratorLink' || mutation === 'rotateOperatorLink';
}
